using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;
using Lanternfall.Bits;

namespace Lanternfall;

public enum LanternfallMode
{
    /// <summary>One caver, five lives, a high-score table.</summary>
    Solo,
    /// <summary>Two players take turns down the same mine; a lost life passes the lantern over.</summary>
    Relay,
}

/// <summary>
/// Lanternfall: Wick goes down into a buried mine, one screen-sized room at a time, where every room is
/// dark. The helmet lantern lights a small circle while its oil lasts; touching a room's brazier lights
/// that room for good and tops up the lantern. Climb ladders and ropes, ride belts and ore buckets, find
/// the red, blue and yellow keys for their doors, find the pick (it breaks cracked rock: walk into a cracked
/// wall, or hold down on a cracked floor), and ride the lift at the foot of the Old Works. Spikes, beetles,
/// embers and any fall of more than six blocks cost a life. The lift goes down to the Drowned Galleries, where
/// sluice levers (press up at one) raise and drop the water in every room of the depth: cork boots float
/// you up to the surface and let you walk on it; without them you can hold your breath for a moment.
/// Eels swim at the surface and leap. Below that, the Ember Seam: lava, steam vents that scald on a cycle,
/// firedamp that a flare or a blaze sets off (the blast shifts rubble, and kills anyone close), and the grapple
/// (up and Green on the ground fires a rope up to the roof). Once a depth has been reached, a new game can
/// start there, with the tools found above it. Holding down while standing still opens the
/// mine map (the game waits). Green jumps (and jumps off ladders and ropes), Blue blazes (burns oil to light
/// everything for a few seconds), Red throws a flare that lights where it lands and stuns beetles. Yellow
/// pauses, as everywhere.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public partial class LanternfallGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    public const float WalkSpeed = 0.6f, BeltSpeed = 0.4f, Gravity = 0.16f, MaxFall = 2.6f;
    private const int RopeGraceTicks = 15;
    public const float JumpSpeed = -2.0f, LeapSpeed = -1.8f, ClimbSpeed = 0.55f, DeadlyFall = 26;
    private const int DeathTicks = 100, HitStopTicks = 8, CrumbleTicks = 26, OilEvery = 50, BlazeTicks = 170, BlazeOil = 10;
    private const int FlareTicks = 420, OverTicks = 300, DigTicks = 24, MapTicks = 24, SafeTicks = 100, LiftTicks = 120, BrazierOil = 30;
    private const int ArriveTicks = 110, BreathTicks = 100, VentCycle = 200, VentWarn = 110, VentOn = 140, GrappleReach = 13;
    private const float WaterPace = 0.2f, FloatSpeed = 0.7f, EelPace = 0.3f;
    private const int T = Mine.Tile, W = Caver.Wide, H = Caver.Tall;

    private readonly LanternfallMode mode;
    private readonly Func<double> clockMs;
    private readonly Caver[] cavers;
    private readonly HashSet<string> taken = new(), opened = new(), lit = new(), seen = new(), broken = new();
    private readonly Dictionary<char, int> keys = new() { ['r'] = 0, ['b'] = 0, ['y'] = 0 };
    private readonly Dictionary<string, int> events = new();
    private readonly MusicLoop music = new();
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, active, overTicks;
    private Room room = null!;
    private (float X, float Y, int Face) entry;
    private bool ended, hasPick, hasBoots, hasGrapple, dugThisTick, choosing;
    private readonly HashSet<string> ropes = new();
    private int choice, unlockedDepth = 1, hardShown = -1000;
    private readonly HashSet<int> flooded = new();
    private int depth = 1, arrive;
    private float waterY = Mine.Height + 8;
    private int digTicks, mapHold, lift, needPickShown = -1000;
    private (int X, int Y)? crackHit;

    /// <param name="pickDepth">Offer the depths already reached as starting points (the arcade does; tests
    /// that script a whole run don't).</param>
    public LanternfallGame(LanternfallMode mode = LanternfallMode.Solo, Func<double>? clockMs = null, bool pickDepth = true)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        cavers = Relay ? new[] { new Caver(0), new Caver(1) } : new[] { new Caver(0) };
        var (x, y) = Mine.StartSpot();
        var c = cavers[0];
        c.X = x;
        c.Y = y;
        c.FallTop = y;
        c.Grounded = true;
        Enter(Mine.Start);
        BannerShow(Relay ? "PLAYER 1" : Mine.Start.Name, Bone, 120);
        unlockedDepth = LoadUnlocked();
        choosing = pickDepth && unlockedDepth > 1;
        choice = unlockedDepth;
    }

    // ---------- Starting deeper ----------

    /// <summary>The deepest depth anyone has ridden a lift down to, kept beside the high scores.</summary>
    private static string UnlockFile => Path.Combine(Path.GetDirectoryName(HighScoreTable.Directory)!, "lanternfall-depth.txt");

    private static int LoadUnlocked()
    {
        try
        {
            return File.Exists(UnlockFile) && int.TryParse(File.ReadAllText(UnlockFile).Trim(), out var d) ? Math.Clamp(d, 1, Mine.Depths.Length) : 1;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    private void SaveUnlocked(int reached)
    {
        if (reached <= unlockedDepth) return;
        unlockedDepth = reached;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UnlockFile)!);
            File.WriteAllText(UnlockFile, reached.ToString());
        }
        catch (Exception e)
        {
            Console.WriteLine($"Lanternfall: couldn't save the depth reached: {e.Message}");
        }
    }

    /// <summary>The picker before play: up and down choose a depth already reached, Green starts.</summary>
    private void Choose(Caver c)
    {
        if (c.UpPressed && choice > 1) { choice--; Sfx.Play(Sfx.Click); }
        if (c.DownPressed && choice < unlockedDepth) { choice++; Sfx.Play(Sfx.Click); }
        if (!c.JumpPressed) return;
        choosing = false;
        Sfx.Play(Sfx.Select);
        if (choice > 1) StartAt(choice);
    }

    /// <summary>Starts the game at a deeper depth, with the tools found in the depths above it.</summary>
    private void StartAt(int d)
    {
        depth = d;
        hasPick = d >= 2;
        hasBoots = d >= 3;
        var (x, y) = Mine.StartSpot(d);
        foreach (var p in cavers) (p.X, p.Y, p.FallTop, p.Face) = (x, y, y, 1);
        var c = cavers[active];
        c.Grounded = true;
        Enter(Mine.StartOf(d));
        BannerShow(Relay ? "PLAYER 1" : Mine.Depth(d).Name, Bone, 120);
    }

    /// <summary>The depth picker is up, waiting for Green.</summary>
    public bool Choosing => choosing;
    public int Choice => choice;
    public int UnlockedDepth => unlockedDepth;

    private bool Relay => mode == LanternfallMode.Relay;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "lanternfall-1p";
    public string HighScoreTitle => "LANTERNFALL";
    /// <summary>Relay has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => Relay ? 0 : cavers[0].Score;

    // Read-only views, for tests and tools.
    public int Ticks => tick;
    public Room Room => room;
    public Caver Active => cavers[active];
    public Caver CaverOf(int seat) => cavers[seat];
    public int Keys(char color) => keys[color];
    public bool IsOpened(string roomKey, char door) => opened.Contains(roomKey + door);
    public bool IsLit(string roomKey) => lit.Contains(roomKey);
    public int RoomsSeen => seen.Count;
    public int RoomsLit => lit.Count;
    public bool HasPick => hasPick;
    public bool HasBoots => hasBoots;
    public bool HasGrapple => hasGrapple;
    /// <summary>Which depth of the mine the game is on (1 the Old Works, 2 the Drowned Galleries).</summary>
    public int Depth => depth;
    /// <summary>Whether this depth's sluices are open (the water is high).</summary>
    public bool Flooded => flooded.Contains(depth);
    /// <summary>The water's surface in the current room, in pixels from the room's top (below the room when dry).</summary>
    public float WaterY => waterY;
    /// <summary>The lift is still setting the caver down at the top of a new depth.</summary>
    public bool Arriving => arrive > 0;
    /// <summary>The mine map is up (Down held while standing still); the game waits.</summary>
    public bool MapOpen { get; private set; }
    public bool IsBroken(string roomKey, int tx, int ty) => broken.Contains($"{roomKey}:{tx},{ty}");
    public int Gems { get; private set; }
    public bool Won { get; private set; }
    public bool Ended => ended;
    /// <summary>How often something happened: a death (SPLAT, OUCH, BITTEN, BURNT, LOST), KEY, DOOR, GEM, OIL,
    /// FLARE, STUN, BLAZE, BRAZIER, CRUMBLE, ROOM, TURN, PICK, DIG, MAP, LIFT, DEPTH, BOOTS, LEVER, SPLASH, DROWNED,
/// GRAPPLE, HOOK, BLAST, FLARES, SCALDED, BLASTED, WIN.</summary>
    public int Count(string what) => events.GetValueOrDefault(what);
    private void Note(string what)
    {
        events[what] = Count(what) + 1;
        switch (what)
        {
            case "GEM": Sfx.PlayVaried(Sfx.Coin); break;
            case "OIL": Sfx.Play(Sfx.Pickup); break;
            case "KEY": Sfx.Play(LanternfallSounds.Key); break;
            case "DOOR": Sfx.Play(Sfx.Match); Sfx.Play(Sfx.Thud, 0.6f); break;
            case "FLARE": Sfx.Play(LanternfallSounds.Flare); break;
            case "BLAZE": Sfx.Play(LanternfallSounds.Blaze); break;
            case "BRAZIER": Sfx.Play(LanternfallSounds.Ignite); break;
            case "CRUMBLE": Sfx.PlayVaried(Sfx.Break, 0.5f); break;
            case "PICK": Sfx.Play(LanternfallSounds.Key); Sfx.Play(Sfx.Pickup, 0.7f); break;
            case "DIG": Sfx.PlayVaried(Sfx.Break); Sfx.Play(Sfx.Thud, 0.5f); break;
            case "MAP": Sfx.Play(Sfx.Select, 0.6f); break;
            case "BOOTS": Sfx.Play(LanternfallSounds.Key); Sfx.Play(Sfx.Pickup, 0.7f); break;
            case "LEVER": Sfx.Play(Sfx.Thud); Sfx.Play(Sfx.Match, 0.7f); break;
            case "SPLASH": Sfx.PlayVaried(Sfx.Swish, 0.6f); break;
            case "DEPTH": Sfx.Play(Sfx.Match); break;
            case "BLAST": Sfx.Play(Sfx.BigExplosion); break;
            case "HOOK": Sfx.Play(LanternfallSounds.Hook); break;
            case "GRAPPLE": Sfx.Play(LanternfallSounds.Key); Sfx.Play(Sfx.Pickup, 0.7f); break;
            case "FLARES": Sfx.Play(Sfx.Pickup); break;
            case "LIFT": Sfx.Play(Sfx.Match); break;
            case "STUN": Sfx.Play(Sfx.Zap, 0.6f); break;
            case "ROOM": Sfx.Play(Sfx.Swish, 0.5f); break;
            case "TURN": Sfx.Play(Sfx.Select); break;
            case "SPLAT": Sfx.Play(Sfx.Thud); Sfx.Play(Sfx.Die); break;
            case "OUCH" or "BITTEN" or "BURNT" or "LOST" or "DROWNED" or "SCALDED" or "BLASTED": Sfx.Play(Sfx.Die); break;
        }
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => ReadPlayer(cavers[0], console);

    /// <summary>Player 2 sits across the table; on their turn the screen turns round to face them, so their stick reads straight.</summary>
    public void Handle2PInput(IPlayerConsole console)
    {
        if (Relay) ReadPlayer(cavers[1], console);
    }

    private void ReadPlayer(Caver c, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        var green = buttons.IsGreenPushed();
        var red = buttons.IsRedPushed();
        var blue = buttons.IsBluePushed();
        c.Left = stick.IsLeft();
        c.Right = stick.IsRight();
        c.Up = stick.IsUp();
        c.DownHeld = stick.IsDown();
        if (green && !c.GreenWas) c.JumpPressed = true;
        if (red && !c.RedWas) c.FlarePressed = true;
        if (blue && !c.BlueWas) c.BlazePressed = true;
        if (c.Up && !c.UpWas) c.UpPressed = true;
        if (c.DownHeld && !c.DownWas) c.DownPressed = true;
        c.UpWas = c.Up;
        c.DownWas = c.DownHeld;
        c.GreenWas = green;
        c.RedWas = red;
        c.BlueWas = blue;

        // Green: can jump. Blue: a blaze's worth of oil. Red: flares left. Only the player whose turn it is
        // is lit. Written only when they change (each write is a slow I2C transfer), or every half second.
        var on = !ended && c.Id == active && !c.Down;
        var lights = (Red: on && c.Flares > 0, Green: on && (c.Grounded || c.Climbing),
            Blue: on && c.Oil >= BlazeOil && c.Blaze == 0, Yellow: false);
        if (lights == c.LightsShown && tick - c.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: lights.Yellow);
        c.LightsShown = lights;
        c.LightsWrittenAt = tick;
    }

    private static void ClearPresses(Caver c) => c.JumpPressed = c.FlarePressed = c.BlazePressed = c.UpPressed = c.DownPressed = false;

    // ---------- Ticks ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - TickMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var ticks = (int)(accumulatedMs / TickMs);
        accumulatedMs -= ticks * TickMs;
        for (var i = 0; i < Math.Min(ticks, 10); i++) Tick();
        // Quiet while a caver lies dead; quicker with the lantern nearly out.
        if (!ended && !cavers[active].Down)
            music.Play(LanternfallMusic.Depths[((choosing ? choice : depth) - 1) % LanternfallMusic.Depths.Length], cavers[active].Oil < 25 ? 1 : 0, choosing ? 0.35f : 0.5f);
    }

    private void Tick()
    {
        tick++;
        UpdateEffects();
        foreach (var other in cavers)
            if (other.Id != active) ClearPresses(other);
        var c = cavers[active];
        if (ended)
        {
            overTicks++;
            ClearPresses(c);
            if (overTicks > OverTicks && State == GameOverState.None) State = Outcome();
            return;
        }
        if (choosing)
        {
            Choose(c);
            ClearPresses(c);
            return;
        }
        if (hitStop > 0)
        {
            hitStop--;
            return;
        }
        if (lift > 0)
        {
            ClearPresses(c);
            RideLift(c);
            return;
        }
        if (arrive > 0)
        {
            ClearPresses(c);
            Arrive(c);
            return;
        }
        if (Map(c)) return;
        UpdateWater(c);
        MoveCreatures();
        foreach (var (vx, vy) in room.Vents)
            if (VentPhase(vx, vy) == VentWarn) Sfx.Play(LanternfallSounds.Steam, 0.4f);
        MoveBuckets(c);
        MoveFlares();
        if (c.Down)
        {
            ClearPresses(c);
            if (++c.DownTicks > DeathTicks) AfterDeath(c);
            return;
        }
        if (tick % OilEvery == 0 && c.Oil > 0) c.Oil--;
        if (c.Blaze > 0) c.Blaze--;
        if (c.Safe > 0) c.Safe--;
        Act(c);
        Levers(c);
        dugThisTick = false;
        if (!Climb(c)) Walk(c);
        if (!dugThisTick) digTicks = 0;
        ClearPresses(c);
        if (c.Down) return;
        if (!Flip(c)) return;
        Hazards(c);
        if (c.Down) return;
        Pickups(c);
        Braziers(c);
    }

    private void Act(Caver c)
    {
        if (c.FlarePressed && c.Flares > 0)
        {
            c.Flares--;
            room.Flares.Add(new Flare { X = c.X + 1.5f, Y = c.Y + 1, Vx = c.Face * 1.3f, Vy = -1.5f, Life = FlareTicks });
            Note("FLARE");
        }
        if (c.BlazePressed && c.Oil >= BlazeOil && c.Blaze == 0)
        {
            c.Oil -= BlazeOil;
            c.Blaze = BlazeTicks;
            AddRing(c.X + 1.5f, c.Y + 1, Lamp, Color2(0xffffff), 22, 0.9f);
            Note("BLAZE");
            // A blaze near firedamp sets it off.
            for (var ty = 0; ty < Mine.Rows; ty++)
            for (var tx = 0; tx < Mine.Cols; tx++)
                if (room[tx, ty] == 'x' && Dist(tx * T + 2, ty * T + 2, c.X + 1.5f, c.Y + 3) < 14)
                {
                    Explode(tx, ty);
                    if (c.Down) return;
                }
        }
        if (c.JumpPressed && c.Up && c.Grounded && !c.Climbing && hasGrapple && Grapple(c)) c.JumpPressed = false;
    }

    /// <summary>Ladders and ropes. Returns true if the caver climbed (or hung on) this tick.</summary>
    /// <remarks>Ropes are forgiving, for an on/off stick: up or down grabs one in the air, a fall that would kill
    /// grabs one by itself, and down on a ledge steps onto a rope hanging beside it or just below it.</remarks>
    private bool Climb(Caver c)
    {
        var cx = (int)MathF.Floor((c.X + 1.5f) / T);
        if (c.RopeGrace > 0) c.RopeGrace--;
        if (!c.Climbing)
        {
            var at = -1;
            if (c.Up && Climbable(cx, Row(c.Y + 5)) && (c.Grounded || c.Vy > -0.5f || (hasBoots && c.Y + H > waterY))) at = cx;
            else if (c.DownHeld && c.Grounded && LadderUnder(c) is { } under) at = under;
            else if (c.DownHeld && c.Grounded && RopeBeside(c) is { } step)
            {
                at = step.Col;
                c.Y = step.Y;
            }
            else if (!c.Grounded && c.Vy > -0.5f && (c.Up || c.DownHeld || FallKills(c)) && InReach(c) is { } grab)
            {
                at = grab.Col;
                c.Y = grab.Y;
            }
            if (at >= 0)
            {
                cx = at;
                c.Climbing = true;
                c.X = cx * T + 0.5f;
                c.Vy = 0;
            }
        }
        if (!c.Climbing) return false;
        if (c.Left || c.Right) c.Face = c.Left ? -1 : 1;
        // Held by the hands (the tile the climb checks) or the chest: at a rope's top the chest is already above it.
        var rope = RopeAt(cx, Row(c.Y + 5)) || RopeAt(cx, Row(c.Y + 3));
        if (c.JumpPressed && (c.Left || c.Right))
        {
            c.Climbing = false;
            c.Vy = LeapSpeed;
            c.FallTop = c.Y;
            (c.RopeLeft, c.RopeGrace) = (cx, RopeGraceTicks);   // Don't catch the rope just jumped from.
            c.Face = c.Left ? -1 : 1;
            Sfx.Play(Sfx.Jump, 0.7f);
            return false;
        }
        if ((c.Left || c.Right) && Standing(c))
        {
            c.Climbing = false;
            return false;
        }
        if (c.Up)
        {
            var ny = c.Y - ClimbSpeed;
            if (Climbable(cx, Row(ny + 5)) || (ny + 5 < 0 && Neighbour(0, -1) != null) || (ny + 5 >= Mine.Height && Neighbour(0, 1) != null)) c.Y = ny;
            else if (!rope)
            {
                c.Y = Row(c.Y + 5) * T - H;   // Off the top of a ladder: stand on it.
                c.Climbing = false;
            }
            c.Walk++;
        }
        else if (c.DownHeld)
        {
            var ny = c.Y + ClimbSpeed;
            if (BoxSolid(c.X, ny, W, H))
            {
                c.Y = Row(ny + H) * T - H;   // Reached the floor.
                c.Climbing = false;
            }
            else if (Climbable(cx, Row(ny + H)) || (ny + H >= Mine.Height && Neighbour(0, 1) != null)) c.Y = ny;
            else if (!rope) c.Climbing = false;   // The bottom of a ladder that ends in the air: let go.
            c.Walk++;
        }
        c.FallTop = c.Y;
        c.Grounded = false;
        return c.Climbing;
    }

    private void Walk(Caver c)
    {
        var dir = (c.Left ? -1 : 0) + (c.Right ? 1 : 0);
        if (dir != 0) c.Face = dir;
        var vx = dir * WalkSpeed;
        if (c.Grounded)
        {
            var (a, b) = FeetTiles(c);
            var ty = Row(c.Y + H + 0.5f);
            for (var tx = a; tx <= b; tx++)
            {
                if (room[tx, ty] == '>') { vx += BeltSpeed; break; }
                if (room[tx, ty] == '<') { vx -= BeltSpeed; break; }
            }
            if (dir != 0) c.Walk++;
        }
        else if (dir == 0) c.Walk = 0;
        if (!hasBoots && c.Y + 3 > waterY) vx *= 0.6f;
        if (vx != 0)
        {
            doorHit = null;
            crackHit = null;
            rubbleHit = false;
            c.X += vx;
            if (BoxSolid(c.X, c.Y, W, H))
            {
                if (doorHit is { } door && keys[char.ToLowerInvariant(door)] > 0) OpenDoor(door);
                if (crackHit is { } crack && dir != 0) Dig(c, crack.X, crack.Y, down: false);
                if (rubbleHit && dir != 0 && tick - hardShown > 150)
                {
                    hardShown = tick;
                    Pop("TOO HARD", c.X + 1, c.Y - 3, Bone);
                }
                c.X = vx > 0 ? MathF.Floor((c.X + W) / T) * T - W : (MathF.Floor(c.X / T) + 1) * T;
            }
        }
        if (c.Grounded && c.DownHeld && dir == 0)
        {
            var (a, b) = FeetTiles(c);
            var ty = Row(c.Y + H + 0.5f);
            for (var tx = a; tx <= b; tx++)
                if (room[tx, ty] == '%')
                {
                    Dig(c, tx, ty, down: true);
                    break;
                }
        }
        if (c.JumpPressed && c.Grounded)
        {
            c.Vy = JumpSpeed;
            c.Grounded = false;
            c.FallTop = c.Y;
            Sfx.Play(Sfx.Jump, 0.8f);
            Dust(c, 3);
        }
        // Water: the cork boots float you up to the surface; without them you sink, slowly.
        var floating = hasBoots && c.Y + H > waterY + 0.05f;
        if (floating) c.Vy = -FloatSpeed;
        else if (!hasBoots && c.Y + 3 > waterY) c.Vy = Math.Min(c.Vy + Gravity * 0.35f, 0.7f);
        else c.Vy = Math.Min(c.Vy + Gravity, MaxFall);
        var ny = c.Y + c.Vy;
        if (floating && ny + H <= waterY)
        {
            ny = waterY - H;
            c.Vy = 0;
            c.Y = ny;
        }
        if (c.Vy > 0)
        {
            var oldFeet = c.Y + H;
            if (oldFeet <= waterY && ny + H >= waterY)
            {
                // Into the water: it breaks the fall.
                if (ny + H - c.FallTop - H > 8) Splash(c.X + 1.5f, waterY);
                c.FallTop = Math.Max(c.FallTop, waterY - H);
            }
            var ty = Row(ny + H);
            var (a, b) = FeetTiles(c);
            var land = false;
            if (Row(oldFeet) < ty || MathF.Abs(oldFeet - ty * T) < 0.01f)
                for (var tx = a; tx <= b; tx++)
                    if (Solid(tx, ty) || (LadderTop(tx, ty) && !c.DownHeld)) land = true;
            float floor = ty * T;
            foreach (var k in room.Buckets)
                if (oldFeet <= k.Y + 0.01f && ny + H >= k.Y && Over(c, k) && (!land || k.Y < floor))
                {
                    land = true;
                    floor = k.Y;
                }
            if (hasBoots && oldFeet <= waterY + 0.01f && ny + H >= waterY && (!land || waterY < floor))
            {
                land = true;
                floor = waterY;
            }
            if (land)
            {
                c.Y = floor - H;
                var fell = c.Y - c.FallTop;
                c.Vy = 0;
                if (fell > DeadlyFall)
                {
                    c.Grounded = true;
                    Die(c, "SPLAT");
                    return;
                }
                if (fell > 6) { Sfx.Play(Sfx.Land, fell > 14 ? 1 : 0.7f); Dust(c, fell > 14 ? 6 : 3); }
                if (fell > 14) Shake(3);
            }
            else c.Y = ny;
        }
        else if (c.Vy < 0)
        {
            if (BoxSolid(c.X, ny, W, H))
            {
                c.Y = (MathF.Floor(ny / T) + 1) * T;
                c.Vy = 0;
            }
            else c.Y = ny;
        }
        c.Grounded = Standing(c);
        if (c.Grounded)
        {
            c.Vy = 0;
            c.FallTop = c.Y;
            Crumble(c);
        }
        else c.FallTop = Math.Min(c.FallTop, c.Y);
    }

    private void Crumble(Caver c)
    {
        var (a, b) = FeetTiles(c);
        var ty = (int)MathF.Round((c.Y + H) / T);
        for (var tx = a; tx <= b; tx++)
        {
            if (room[tx, ty] != '~' || room.Crumbled.Contains((tx, ty))) continue;
            var held = room.Crumbling.GetValueOrDefault((tx, ty)) + 1;
            room.Crumbling[(tx, ty)] = held;
            if (held <= CrumbleTicks) continue;
            room.Crumbled.Add((tx, ty));
            Note("CRUMBLE");
            for (var k = 0; k < 10; k++) debris.Add(tx * T + Rand(0, 4), ty * T + Rand(0, 4), Rand(-0.2f, 0.2f), Rand(0, 0.5f), room.Def.High, 30);
        }
    }

    /// <summary>Walking or climbing off the room's edge flips to the next room. False if the caver died doing it.</summary>
    private bool Flip(Caver c)
    {
        if (c.X < -1.5f)
        {
            if (Neighbour(-1, 0) is { } next) { c.X += Mine.Width; Enter(next); }
            else c.X = -1.5f;
        }
        else if (c.X + W > Mine.Width + 1.5f)
        {
            if (Neighbour(1, 0) is { } next) { c.X -= Mine.Width; Enter(next); }
            else c.X = Mine.Width + 1.5f - W;
        }
        if (c.Y + 3 > Mine.Height)
        {
            if (Neighbour(0, 1) is { } next)
            {
                c.Y -= Mine.Height;
                c.FallTop -= Mine.Height;
                Enter(next);
            }
            else
            {
                Die(c, "LOST");
                return false;
            }
        }
        else if (c.Y + 3 < 0 && Neighbour(0, -1) is { } above)
        {
            c.Y += Mine.Height;
            c.FallTop += Mine.Height;
            Enter(above);
        }
        return true;
    }

    private void Hazards(Caver c)
    {
        for (var ty = Row(c.Y); ty <= Row(c.Y + H - 0.01f); ty++)
        for (var tx = Col(c.X); tx <= Col(c.X + W - 0.01f); tx++)
            if (room[tx, ty] is '^' or 'a' && c.Y + H > ty * T + 1.5f)
            {
                Die(c, room[tx, ty] == 'a' ? "BURNT" : "OUCH");
                return;
            }
        foreach (var (vx, vy) in room.Vents)
            if (VentPhase(vx, vy) >= VentOn && c.X + W - 0.5f > vx * T && c.X + 0.5f < vx * T + T && c.Y + H > vy * T - 12 && c.Y < vy * T)
            {
                Die(c, "SCALDED");
                return;
            }
        if (!hasBoots && c.Y + 1 > waterY)
        {
            if (++c.Breath > BreathTicks)
            {
                Die(c, "DROWNED");
                return;
            }
            if (c.Breath % 14 == 0) glow.Add(c.X + 1.5f, c.Y, Rand(-0.1f, 0.1f), -0.5f, Color2(0xbfe8ff), 16);
        }
        else c.Breath = 0;
        foreach (var e in room.Creatures)
        {
            if (c.Safe > 0 || e.Out || (e.Kind == 'c' && e.Stun > 0)) continue;
            if (c.X + W - 0.6f > e.X && c.X + 0.6f < e.X + e.Width && c.Y + H - 0.5f > e.Y && c.Y + 0.5f < e.Y + Creature.Height)
            {
                Die(c, e.Kind == 'e' ? "BURNT" : "BITTEN");
                return;
            }
        }
    }

    private void Pickups(Caver c)
    {
        foreach (var o in room.Items)
        {
            if (o.Gone || !(c.X + W > o.X && c.X < o.X + T && c.Y + H > o.Y && c.Y < o.Y + T)) continue;
            o.Gone = true;
            taken.Add(o.Id);
            float x = o.X + 2, y = o.Y + 2;
            switch (o.Kind)
            {
                case 'g':
                    Gems++;
                    c.Score += 100;
                    Burst(x, y, 12, Crystal, 1.6f);
                    Pop("+100", x, y - 4, Crystal);
                    Note("GEM");
                    break;
                case 'o':
                    c.Oil = Math.Min(Caver.FullOil, c.Oil + 40);
                    Burst(x, y, 8, Lamp, 1.2f);
                    Pop("OIL", x, y - 4, Lamp);
                    Note("OIL");
                    break;
                case 'p':
                    hasPick = true;
                    c.Score += 100;
                    Burst(x, y, 14, Color.White, 1.8f);
                    Pop("PICK", x, y - 4, Color.White);
                    BannerShow("DIG CRACKED ROCK", Bone, 150);
                    Note("PICK");
                    break;
                case 'j':
                    hasGrapple = true;
                    c.Score += 100;
                    Burst(x, y, 14, Color.White, 1.8f);
                    Pop("GRAPPLE", x, y - 4, Color.White);
                    BannerShow("UP AND GREEN: ROPE UP", Bone, 170);
                    Note("GRAPPLE");
                    break;
                case 'n':
                    c.Flares = Math.Min(Caver.StartFlares, c.Flares + 2);
                    Burst(x, y, 8, FlareRed, 1.2f);
                    Pop("FLARES", x, y - 4, FlareRed);
                    Note("FLARES");
                    break;
                case 'k':
                    hasBoots = true;
                    c.Score += 100;
                    Burst(x, y, 14, Color.White, 1.8f);
                    Pop("BOOTS", x, y - 4, Color.White);
                    BannerShow("CORK BOOTS: YOU FLOAT", Bone, 160);
                    Note("BOOTS");
                    break;
                case 'v':
                    o.Gone = false;
                    taken.Remove(o.Id);
                    if (!c.Grounded || lift > 0) break;
                    lift = 1;
                    c.X = o.X + 0.5f;
                    c.Face = 1;
                    c.Walk = 0;
                    Note("LIFT");
                    BannerShow("GOING DOWN", Gold, LiftTicks);
                    return;
                case 'r' or 'b' or 'y':
                    keys[o.Kind]++;
                    c.Score += 50;
                    Burst(x, y, 14, KeyColor(o.Kind), 1.8f);
                    Pop("KEY", x, y - 4, KeyColor(o.Kind));
                    Note("KEY");
                    break;
                case '*':
                    Win(c, x, y);
                    return;
            }
        }
    }

    private void Braziers(Caver c)
    {
        if (lit.Contains(room.Key)) return;
        for (var ty = Row(c.Y); ty <= Row(c.Y + H - 0.01f); ty++)
        for (var tx = Col(c.X); tx <= Col(c.X + W - 0.01f); tx++)
        {
            if (room[tx, ty] != 'L') continue;
            lit.Add(room.Key);
            litFade = 0;
            c.Score += 50;
            c.Oil = Math.Min(Caver.FullOil, c.Oil + BrazierOil);
            Note("BRAZIER");
            Flash(Flame, 6);
            AddRing(tx * T + 2, ty * T + 1, Lamp, Flame, 30, 0.9f);
            for (var k = 0; k < 20; k++) glow.Add(tx * T + 2, ty * T + 1, Rand(-0.7f, 0.7f), Rand(-1.6f, 0), k % 3 == 0 ? Gold : Flame, 30);
            Pop("LIT", tx * T + 2, ty * T - 6, Gold);
            return;
        }
    }

    private void MoveCreatures()
    {
        foreach (var e in room.Creatures)
        {
            if (e.Kind == 'f')
            {
                MoveEel(e);
                continue;
            }
            // Beetles and embers caught under water sit it out until it drains.
            e.Out = e.Y + 1.5f > waterY;
            if (e.Out) continue;
            if (e.Kind == 'c')
            {
                if (e.Stun > 0)
                {
                    e.Stun--;
                    continue;
                }
                var nx = e.X + e.Dir * 0.3f;
                var ty = Row(e.Y + 1);
                var ax = Col(e.Dir > 0 ? nx + 3.99f : nx);
                // They turn at a drop, and a tile short of a ladder coming up through their floor, so a caver
                // climbing in isn't bitten as they arrive.
                if (nx < 0 || nx + 4 > Mine.Width || Solid(ax, ty) || !Solid(ax, ty + 1) || room[ax + e.Dir, ty + 1] == 'H') e.Dir = -e.Dir;
                else e.X = nx;
            }
            else
            {
                e.Y += e.Vy;
                if (e.Y < 0 || e.Y + 3 > Mine.Height || BoxSolid(e.X, e.Y, 3, 3))
                {
                    e.Vy = -e.Vy;
                    e.Y += e.Vy;
                }
                if (tick % 5 == 0) glow.Add(e.X + 1 + Rand(0, 1), e.Y + 1.5f, Rand(-0.15f, 0.15f), -0.2f, Gold, 10);
            }
        }
    }

    private void MoveFlares()
    {
        foreach (var f in room.Flares)
        {
            f.Life--;
            if (room[Col(f.X), Row(f.Y)] == 'x')
            {
                f.Life = 0;
                Explode(Col(f.X), Row(f.Y));
                continue;
            }
            if (room[Col(f.X), Row(f.Y + 0.6f)] == 'a')
            {
                f.Life = 0;
                Burst(f.X, f.Y, 8, Flame, 1.2f);
                continue;
            }
            if (f.Y > waterY)
            {
                f.Life = 0;
                for (var k = 0; k < 6; k++) glow.Add(f.X, waterY, Rand(-0.3f, 0.3f), Rand(-0.8f, -0.2f), Color2(0xbfe8ff), 14);
                continue;
            }
            if (!f.Landed)
            {
                f.Vy += 0.12f;
                f.X += f.Vx;
                if (BoxSolid(f.X - 0.5f, f.Y - 0.5f, 1, 1))
                {
                    f.X -= f.Vx;
                    f.Vx = -f.Vx * 0.4f;
                }
                f.Y += f.Vy;
                if (BoxSolid(f.X - 0.5f, f.Y - 0.5f, 1, 1))
                {
                    f.Y -= f.Vy;
                    if (f.Vy > 0)
                    {
                        f.Landed = true;
                        Burst(f.X, f.Y, 10, FlareRed, 1.6f);
                    }
                    f.Vy = 0;
                }
                if (f.Y > Mine.Height + 2 || f.X < -2 || f.X > Mine.Width + 2) f.Life = 0;
                else glow.Add(f.X, f.Y, 0, 0, FlareRed, 8);
                continue;
            }
            if (tick % 3 == 0) glow.Add(f.X, f.Y - 1, Rand(-0.3f, 0.3f), Rand(-0.9f, -0.5f), tick % 2 == 0 ? Gold : FlareRed, 12);
            foreach (var e in room.Creatures)
                if (e.Kind == 'c' && !e.Out && Dist(e.X + 2, e.Y + 1.5f, f.X, f.Y) < 13)
                {
                    if (e.Stun == 0) Note("STUN");
                    e.Stun = Math.Max(e.Stun, 40);
                }
        }
        room.Flares.RemoveAll(f => f.Life <= 0);
    }

    /// <summary>Breaking cracked rock with the pick: keep pushing into it (or hold down on it) and the whole
    /// run of cracked blocks gives way. Without the pick it just says so.</summary>
    private void Dig(Caver c, int tx, int ty, bool down)
    {
        if (!hasPick)
        {
            if (tick - needPickShown > 120)
            {
                needPickShown = tick;
                Pop("NEED PICK", c.X + 1, c.Y - 3, Bone);
            }
            return;
        }
        dugThisTick = true;
        digTicks++;
        if (digTicks % 6 == 1)
        {
            Sfx.PlayVaried(Sfx.Break, 0.35f);
            for (var k = 0; k < 3; k++) debris.Add(tx * T + Rand(0, 4), ty * T + Rand(0, 4), Rand(-0.6f, 0.6f), Rand(-0.8f, 0), room.Def.High, 20);
            Shake(2);
        }
        if (digTicks < DigTicks) return;
        digTicks = 0;
        // The whole run: up and down for a wall, along for a floor.
        var (dx, dy) = down ? (1, 0) : (0, 1);
        var (x0, y0) = (tx, ty);
        while (room[x0 - dx, y0 - dy] == '%') (x0, y0) = (x0 - dx, y0 - dy);
        for (var (x, y) = (x0, y0); room[x, y] == '%'; (x, y) = (x + dx, y + dy))
        {
            room.Set(x, y, '.');
            broken.Add($"{room.Key}:{x},{y}");
            for (var k = 0; k < 12; k++)
                debris.Add(x * T + Rand(0, 4), y * T + Rand(0, 4), Rand(-0.5f, 0.5f), Rand(-0.6f, 0.4f), k % 3 == 0 ? room.Def.High : room.Def.Stone, 30 + (int)Rand(0, 20));
        }
        c.Score += 20;
        Shake(8);
        Note("DIG");
    }

    /// <summary>Holding down while standing still brings up the map, and the mine waits while it's up.</summary>
    private bool Map(Caver c)
    {
        var still = !c.Down && c.Grounded && !c.Climbing && c.DownHeld && !c.Left && !c.Right && !c.Up
                    && !(hasPick && UnderFeet(c, '%')) && !UnderFeetLadder(c);
        mapHold = still ? mapHold + 1 : 0;
        if (MapOpen && !c.DownHeld)
        {
            MapOpen = false;
            mapHold = 0;
        }
        else if (!MapOpen && mapHold >= MapTicks)
        {
            MapOpen = true;
            Note("MAP");
        }
        if (MapOpen) ClearPresses(c);
        return MapOpen;
    }

    private bool UnderFeet(Caver c, char tile)
    {
        var (a, b) = FeetTiles(c);
        var ty = Row(c.Y + H + 0.5f);
        for (var tx = a; tx <= b; tx++)
            if (room[tx, ty] == tile) return true;
        return false;
    }

    private bool UnderFeetLadder(Caver c) => Climbable((int)MathF.Floor((c.X + 1.5f) / T), Row(c.Y + H + 0.5f));

    /// <summary>Ore buckets run along their cables, carrying whoever stands on the rim.</summary>
    private void MoveBuckets(Caver c)
    {
        foreach (var k in room.Buckets)
        {
            var rider = !c.Down && !c.Climbing && c.Vy >= 0 && MathF.Abs(c.Y + H - k.Y) < 0.06f && Over(c, k);
            k.Dx = 0;
            if (k.Wait > 0)
            {
                k.Wait--;
                continue;
            }
            var nx = Math.Clamp(k.X + k.Dir * Bucket.Pace, k.MinX, k.MaxX);
            k.Dx = nx - k.X;
            k.X = nx;
            if (nx <= k.MinX || nx >= k.MaxX)
            {
                k.Dir = -k.Dir;
                k.Wait = Bucket.WaitTicks;
            }
            if (!rider) continue;
            c.X += k.Dx;
            if (BoxSolid(c.X, c.Y, W, H)) c.X -= k.Dx;
        }
    }

    /// <summary>Into the lift cage and down out of the Old Works.</summary>
    private void RideLift(Caver c)
    {
        lift++;
        if (lift > 30) c.Y += 0.5f;
        if (lift % 10 == 0) Sfx.Play(Sfx.Tick, 0.4f);
        if (lift < LiftTicks) return;
        lift = 0;
        if (depth < Mine.Depths.Length) Descend(c);
        else Win(c, c.X + 1.5f, c.Y);
    }

    private int LitIn(int d) => lit.Count(k => k.StartsWith(d + ":"));

    /// <summary>The lift reaches the bottom: a bonus for the depth just cleared, then down into the next.</summary>
    private void Descend(Caver c)
    {
        var bonus = 1000 + LitIn(depth) * 100;
        c.Score += bonus;
        // A fresh box of flares waits at the foot of every lift.
        foreach (var p in cavers) p.Flares = Caver.StartFlares;
        depth++;
        SaveUnlocked(depth);
        var (x, y) = Mine.StartSpot(depth);
        (c.X, c.Y, c.Face, c.Vy) = (x, y - (ArriveTicks - 20) * 0.5f, 1, 0);
        c.FallTop = c.Y;
        c.Climbing = false;
        c.Grounded = false;
        Enter(Mine.StartOf(depth));
        arrive = 1;
        Note("DEPTH");
        BannerShow($"DEPTH {depth}", Gold, 90);
        Pop("+" + bonus, x + 1, y - 8, Gold);
    }

    /// <summary>The cage lowers the caver into the new depth's first room.</summary>
    private void Arrive(Caver c)
    {
        var (x, y) = Mine.StartSpot(depth);
        arrive++;
        c.Y = Math.Min(y, c.Y + 0.5f);
        if (arrive == ArriveTicks / 2) BannerShow(Mine.Depth(depth).Name, Bone, 120);
        if (arrive < ArriveTicks || c.Y < y) return;
        arrive = 0;
        (c.X, c.Y) = (x, y);
        c.Grounded = true;
        c.FallTop = c.Y;
        entry = (c.X, c.Y, c.Face);
    }

    // ---------- The Ember Seam ----------

    /// <summary>Where a steam vent is in its cycle: quiet, then hissing (a warning), then scalding from VentOn.</summary>
    private int VentPhase(int tx, int ty) => (tick + tx * 53 + ty * 29) % VentCycle;
    /// <summary>For tests: whether the vent at (tx, ty) is quiet, and for how many more ticks.</summary>
    public int VentQuietFor(int tx, int ty) => Math.Max(0, VentWarn - VentPhase(tx, ty));

    /// <summary>Up and Green on the ground: the hook flies straight up and bites the first rock above, and a
    /// rope drops from it to the caver's feet. It stays for good.</summary>
    private bool Grapple(Caver c)
    {
        var cx = (int)MathF.Floor((c.X + 1.5f) / T);
        var head = Row(c.Y);
        var feet = Row(c.Y + H - 0.01f);
        int? top = null;
        for (var r = head - 1; r >= Math.Max(0, head - GrappleReach); r--)
            if (Solid(cx, r)) { top = r + 1; break; }
        if (top is not { } t || t > head - 2)
        {
            Pop("NO HOLD", c.X + 1, c.Y - 3, Bone);
            Sfx.Play(Sfx.Error, 0.5f);
            return false;
        }
        for (var r = t; r <= feet; r++)
        {
            if (room[cx, r] != '.') continue;
            room.Set(cx, r, '|');
            ropes.Add($"{room.Key}:{cx},{r}");
        }
        for (var k = 0; k < 12; k++) glow.Add(cx * T + 2, t * T + Rand(0, (feet - t) * T), Rand(-0.2f, 0.2f), Rand(-1.5f, -0.5f), k % 2 == 0 ? Rope : Color.White, 14);
        debris.Add(cx * T + 2, t * T, 0, 0.3f, Steel, 20);
        Shake(3);
        Note("HOOK");
        c.X = cx * T + 0.5f;
        c.Climbing = true;
        c.Vy = 0;
        return true;
    }

    /// <summary>Firedamp going up: the whole pocket burns at once. Rubble and cracked rock near it are
    /// thrown aside, beetles caught in it are gone, and a caver too close goes with them.</summary>
    private void Explode(int tx, int ty)
    {
        var gas = new HashSet<(int, int)>();
        var todo = new Stack<(int X, int Y)>();
        todo.Push((tx, ty));
        while (todo.Count > 0)
        {
            var (x, y) = todo.Pop();
            if (room[x, y] != 'x' || !gas.Add((x, y))) continue;
            todo.Push((x + 1, y)); todo.Push((x - 1, y)); todo.Push((x, y + 1)); todo.Push((x, y - 1));
        }
        if (gas.Count == 0) return;
        foreach (var (x, y) in gas)
        {
            room.Set(x, y, '.');
            broken.Add($"{room.Key}:{x},{y}");
            for (var k = 0; k < 6; k++)
                glow.Add(x * T + Rand(0, 4), y * T + Rand(0, 4), Rand(-1.2f, 1.2f), Rand(-1.4f, 0.6f), k % 3 == 0 ? Color.White : k % 3 == 1 ? Gold : Flame, 30 + (int)Rand(0, 20), 0.04f);
            for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
            {
                var (bx, by) = (x + dx, y + dy);
                if (room[bx, by] is not ('&' or '%')) continue;
                room.Set(bx, by, '.');
                broken.Add($"{room.Key}:{bx},{by}");
                for (var k = 0; k < 10; k++)
                    debris.Add(bx * T + Rand(0, 4), by * T + Rand(0, 4), Rand(-1.2f, 1.2f), Rand(-1.2f, 0.2f), k % 2 == 0 ? room.Def.High : room.Def.Stone, 40);
            }
        }
        var (cx, cy) = (gas.Average(g => g.Item1) * T + 2, gas.Average(g => g.Item2) * T + 2);
        Flash(Gold, 10);
        Shake(16);
        for (var k = 0; k < 3; k++) AddRing((float)cx, (float)cy, Gold, Flame, 18 + k * 10, 0.9f + k * 0.3f);
        Note("BLAST");
        room.Creatures.RemoveAll(e => gas.Any(g => Dist(g.Item1 * T + 2, g.Item2 * T + 2, e.X + 2, e.Y + 1.5f) < 10));
        var c = cavers[active];
        if (!c.Down && gas.Any(g => Dist(g.Item1 * T + 2, g.Item2 * T + 2, c.X + 1.5f, c.Y + 3) < 9)) Die(c, "BLASTED");
    }

    // ---------- Water ----------

    /// <summary>Where the water's surface sits in a room for the way its depth's sluices are set.</summary>
    private float WaterTarget(RoomDef def)
    {
        var row = flooded.Contains(def.Depth) ? def.WaterHigh : def.WaterLow;
        return row >= Mine.Rows ? Mine.Height + 8 : row * T;
    }

    /// <summary>The water rises or falls toward its level, lifting or lowering whoever stands on it.</summary>
    private void UpdateWater(Caver c)
    {
        var target = WaterTarget(room.Def);
        if (waterY == target) return;
        var step = Math.Sign(target - waterY) * Math.Min(WaterPace, Math.Abs(target - waterY));
        var riding = hasBoots && !c.Down && !c.Climbing && MathF.Abs(c.Y + H - waterY) < 0.06f;
        waterY += step;
        if (riding && !BoxSolid(c.X, c.Y + step, W, H))
        {
            c.Y += step;
            c.FallTop = c.Y;
        }
        if (tick % 6 == 0 && waterY < Mine.Height)
            glow.Add(Rand(2, Mine.Width - 2), waterY, Rand(-0.2f, 0.2f), Rand(-0.5f, -0.1f), Color2(0x9fd8ff), 14);
        if (tick % 24 == 0) Sfx.PlayVaried(Sfx.Swish, 0.25f);
    }

    /// <summary>Up at a sluice lever (or a pull chain) opens or shuts every sluice in the depth.</summary>
    private void Levers(Caver c)
    {
        if (!c.UpPressed) return;
        for (var ty = Row(c.Y); ty <= Row(c.Y + H - 0.01f); ty++)
        for (var tx = Col(c.X); tx <= Col(c.X + W - 0.01f); tx++)
        {
            if (room[tx, ty] != 'l') continue;
            if (!flooded.Remove(depth)) flooded.Add(depth);
            leverPulled = 0;
            Note("LEVER");
            Shake(8);
            BannerShow(Flooded ? "THE WATER RISES" : "THE WATER FALLS", Color2(0x9fd8ff), 120);
            return;
        }
    }

    private void Splash(float x, float y)
    {
        Note("SPLASH");
        for (var k = 0; k < 10; k++) glow.Add(x, y, Rand(-0.8f, 0.8f), Rand(-1.2f, -0.3f), k % 2 == 0 ? Color2(0x9fd8ff) : Color.White, 18);
    }

    /// <summary>An eel swims just under the surface, turning at walls, and leaps clear of it now and then.
    /// With no water in the room it's nowhere to be seen.</summary>
    private void MoveEel(Creature e)
    {
        e.Out = waterY >= Mine.Height - 2;
        if (e.Out) return;
        var swimY = Math.Min(waterY + 1, Mine.Height - Creature.Height);
        var nx = e.X + e.Dir * EelPace;
        var row = Row(swimY + 1);
        var ax = Col(e.Dir > 0 ? nx + 3.99f : nx);
        if (nx < 0 || nx + 4 > Mine.Width || Solid(ax, row) || Solid(ax, Row(waterY + 0.5f))) e.Dir = -e.Dir;
        else e.X = nx;
        if (e.Leaping)
        {
            e.Y += e.Vy;
            e.Vy += 0.09f;
            if (e.Vy > 0 && e.Y >= swimY)
            {
                e.Leaping = false;
                e.Y = swimY;
                e.Timer = 100 + (int)(e.X * 7) % 80;
                Splash(e.X + 2, waterY);
            }
            return;
        }
        e.Y = swimY;
        if (--e.Timer > 0) return;
        e.Leaping = true;
        e.Vy = -1.6f;
        Splash(e.X + 2, waterY);
    }

    // ---------- Rooms, deaths, turns and the end ----------

    private void Enter(RoomDef def)
    {
        room = new Room(def, taken, broken, ropes);
        waterY = WaterTarget(def);
        var c = cavers[active];
        entry = (c.X, c.Y, c.Face);
        if (seen.Add(def.Key) && seen.Count > 1) Note("ROOM");
        litFade = lit.Contains(def.Key) ? 99 : 0;
        BannerShow(def.Name, Bone, 90);
    }

    private RoomDef? Neighbour(int dx, int dy) => Mine.At(depth, room.Def.Col + dx, room.Def.Row + dy);

    private void Die(Caver c, string why)
    {
        if (c.Down) return;
        c.Down = true;
        c.DownTicks = 0;
        c.Climbing = false;
        c.Lives--;
        Note(why);
        hitStop = HitStopTicks;
        Shake(14);
        Flash(Color2(0xff3b30), 5);
        for (var y = 0; y < H; y++)
        for (var x = 0; x < W; x++)
            glow.Add(c.X + x, c.Y + y, (x - 1) * 0.5f + Rand(-0.5f, 0.5f), -0.8f - Rand(0, 1), y < 1 ? Helmet : y < 2 ? Skin : Suit, 40 + (int)Rand(0, 30), 0.08f);
        Pop(why, c.X + 1, c.Y - 2, Color2(0xff4f4f));
    }

    private void AfterDeath(Caver c)
    {
        c.Down = false;
        var next = active;
        if (Relay)
        {
            var other = cavers[1 - active];
            if (other.Lives > 0) next = other.Id;
        }
        if (cavers[next].Lives <= 0)
        {
            End();
            return;
        }
        if (next != active)
        {
            active = next;
            Note("TURN");
        }
        var door = entry;
        Enter(room.Def);
        entry = door;   // Back at the way in, not where it went wrong.
        var p = cavers[active];
        (p.X, p.Y, p.Face) = (entry.X, entry.Y, entry.Face);
        p.Vy = 0;
        p.FallTop = p.Y;
        p.Down = false;
        p.Walk = 0;
        p.Safe = SafeTicks;
        var cx = (int)MathF.Floor((p.X + 1.5f) / T);
        p.Grounded = Standing(p);
        p.Climbing = Climbable(cx, Row(p.Y + 5)) && !p.Grounded;
        if (Relay) BannerShow(active == 0 ? "PLAYER 1" : "PLAYER 2", active == 0 ? Suit : Seat2, 100);
    }

    private void Win(Caver c, float x, float y)
    {
        Won = true;
        c.Score += 1000 + Math.Max(0, 12000 - tick / 6) + LitIn(depth) * 100;
        Note("WIN");
        for (var k = 0; k < 40; k++) glow.Add(x, y, Rand(-1.5f, 1.5f), Rand(-1.5f, 1.5f), k % 2 == 0 ? Heart : Color2(0xffffff), 60, 0.03f);
        Flash(Heart, 8);
        for (var k = 0; k < 3; k++) AddRing(x, y, Heart, Color2(0xffffff), 20 + k * 12, 0.8f + k * 0.3f);
        End();
    }

    private void End()
    {
        ended = true;
        overTicks = 0;
    }

    private GameOverState Outcome()
    {
        if (!Relay) return GameOverState.EndOfGame;
        var (a, b) = (cavers[0].Score, cavers[1].Score);
        return a > b ? GameOverState.Player1Wins : b > a ? GameOverState.Player2Wins : GameOverState.Draw;
    }

    // ---------- Tiles ----------

    private char? doorHit;
    private bool rubbleHit;
    private static int Row(float y) => (int)MathF.Floor(y / T);
    private static int Col(float x) => (int)MathF.Floor(x / T);

    private bool Solid(int tx, int ty)
    {
        var c = room[tx, ty];
        switch (c)
        {
            case '#' or '>' or '<':
                return true;
            case '%':
                crackHit = (tx, ty);
                return true;
            case '&':
                rubbleHit = true;
                return true;
            case 'w':
                return true;
            case '~':
                return !room.Crumbled.Contains((tx, ty));
            case 'R' or 'B' or 'Y':
                if (opened.Contains(room.Key + c)) return false;
                doorHit = c;
                return true;
            default:
                return false;
        }
    }

    private bool RopeAt(int tx, int ty) => ty is >= 0 and < Mine.Rows && room[tx, ty] == '|';

    /// <summary>Standing on a ladder (even partly): its column, the one under the caver's middle first; null if none.</summary>
    private int? LadderUnder(Caver c)
    {
        var cx = (int)MathF.Floor((c.X + 1.5f) / T);
        var (a, b) = FeetTiles(c);
        var ty = Row(c.Y + H + 0.5f);
        foreach (var tx in new[] { cx, a, b }.Distinct())
            if (Climbable(tx, ty) && !BoxSolid(tx * T + 0.5f, c.Y, W, H)) return tx;
        return null;
    }

    /// <summary>A rope or ladder in the air by the caver's chest or hands, or whose top is just under their feet:
    /// where to hang on it, the nearest column first; null if none.</summary>
    private (int Col, float Y)? InReach(Caver c)
    {
        var cx = (int)MathF.Floor((c.X + 1.5f) / T);
        var (a, b) = FeetTiles(c);
        foreach (var tx in new[] { cx, a, b }.Distinct())
        {
            if (tx < 0 || tx >= Mine.Cols || (c.RopeGrace > 0 && tx == c.RopeLeft)) continue;
            if (Hang(tx, c.Y, Row(c.Y + 3), Row(c.Y + H + 3), ladders: true) is { } y) return (tx, y);
        }
        return null;
    }

    /// <summary>Standing on a ledge: a rope within a tile of the caver's side, hanging level with the floor or
    /// starting just below it, that down can step onto. Where to hang on it, or null.</summary>
    private (int Col, float Y)? RopeBeside(Caver c)
    {
        var cx = (int)MathF.Floor((c.X + 1.5f) / T);
        var floor = Row(c.Y + H + 0.5f);
        var toward = c.Left ? -1 : c.Right ? 1 : 0;
        var cols = Enumerable.Range(cx - 2, 5).OrderBy(tx => toward != 0 && Math.Sign(tx - cx) == toward ? 0 : 1)
                                               .ThenBy(tx => MathF.Abs(tx * T + 2 - (c.X + 1.5f)));
        foreach (var tx in cols)
        {
            if (tx < 0 || tx >= Mine.Cols) continue;
            var gap = tx < cx ? c.X - (tx + 1) * T : tx > cx ? tx * T - (c.X + W) : 0;
            if (gap > T) continue;
            var clear = true;
            for (var k = Math.Min(tx, cx); k <= Math.Max(tx, cx); k++)
                if (BoxSolid(k * T + 0.5f, c.Y, W, H)) clear = false;
            if (clear && Hang(tx, c.Y, floor, floor + 1) is { } y) return (tx, y);
        }
        return null;
    }

    /// <summary>The topmost rope tile (or ladder tile too) in column tx between rows from and to: the caver's Y
    /// holding it (no higher than now, hands on that tile), if the column is open there; otherwise null.</summary>
    private float? Hang(int tx, float y, int from, int to, bool ladders = false)
    {
        for (var ty = from; ty <= to; ty++)
        {
            if (!RopeAt(tx, ty) && !(ladders && ty is >= 0 and < Mine.Rows && room[tx, ty] == 'H')) continue;
            var at = Math.Max(y, ty * T - 5);
            return BoxSolid(tx * T + 0.5f, at, W, H) ? null : at;
        }
        return null;
    }

    /// <summary>Whether the caver, falling now, would hit the ground hard enough to die (water breaks a fall).</summary>
    private bool FallKills(Caver c)
    {
        if (c.Vy <= 0) return false;
        var (a, b) = FeetTiles(c);
        for (var ty = Row(c.Y + H); ty < Mine.Rows; ty++)
        {
            if (ty * T >= waterY) return false;
            for (var tx = a; tx <= b; tx++)
                if (Solid(tx, ty) || LadderTop(tx, ty)) return ty * T - H - c.FallTop > DeadlyFall;
        }
        return waterY > Mine.Height;   // Out of the bottom of the room, onto who knows what.
    }

    private bool Climbable(int tx, int ty) => room[tx, ty] is 'H' or '|';
    private bool LadderTop(int tx, int ty) => room[tx, ty] == 'H' && room[tx, ty - 1] != 'H';

    private bool BoxSolid(float x, float y, float w, float h)
    {
        for (var ty = Row(y); ty <= Row(y + h - 0.01f); ty++)
        for (var tx = Col(x); tx <= Col(x + w - 0.01f); tx++)
            if (Solid(tx, ty)) return true;
        return false;
    }

    private static (int, int) FeetTiles(Caver c) => (Col(c.X), Col(c.X + W - 0.01f));

    private bool Standing(Caver c)
    {
        var ty = Row(c.Y + H + 0.05f);
        var (a, b) = FeetTiles(c);
        if (MathF.Abs(c.Y + H - ty * T) <= 0.06f)
            for (var tx = a; tx <= b; tx++)
                if (Solid(tx, ty) || LadderTop(tx, ty)) return true;
        if (hasBoots && MathF.Abs(c.Y + H - waterY) < 0.06f) return true;
        return OnBucket(c) != null;
    }

    private static bool Over(Caver c, Bucket k) => c.X + W > k.X + 0.5f && c.X < k.X + Bucket.Wide - 0.5f;

    private Bucket? OnBucket(Caver c) => room.Buckets.FirstOrDefault(k => MathF.Abs(c.Y + H - k.Y) < 0.06f && Over(c, k));

    private void OpenDoor(char door)
    {
        keys[char.ToLowerInvariant(door)]--;
        opened.Add(room.Key + door);
        doorOpening = 0;
        Note("DOOR");
        Shake(6);
        var c = cavers[active];
        Pop("OPEN", c.X + 1, c.Y - 3, Color2(0xffffff));
    }

    private static float Dist(float x0, float y0, float x1, float y1) => MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
}
