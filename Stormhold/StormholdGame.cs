using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Pinball;
using Core.Scores;
using Core.Sounds;

namespace Stormhold;

/// <summary>
/// Stormhold: a fortress pinball table in a thunderstorm, on real-size physics (Core.Pinball).
/// Shoot the Skybridge ramp to light the bell tower lock; three locks start Tempest multiball,
/// where every Skybridge is a jackpot. After two Tempests the tower lights Eye of the Storm.
/// Two players take turns ball by ball, and the table turns to face whoever is shooting.
/// </summary>
public sealed partial class StormholdGame : IDuoPlayableGameElement, IOwnButtonLights, IHighScoreGame, IClockTimed
{
    internal const int TicksPerSecond = 60, Substeps = 20;
    private const double StepMs = 1000.0 / TicksPerSecond;
    private const float Dt = 1f / (TicksPerSecond * Substeps);
    internal const int BallsPerGame = 3;
    private const int SaverTicks = 10 * TicksPerSecond, EyeTicks = 60 * TicksPerSecond, DrainTicks = 90, TurnTicks = 80;
    private const int SaucerHoldTicks = 66, AutoLaunchTicks = 36;
    internal const int JackpotStart = 25000, JackpotStep = 5000;

    internal enum Phase { Plunge, Play, Drained, Turn, Over }

    /// <summary>Timed missions, started at the bell tower once a Gale loop has lit one. Taken in turn.</summary>
    internal enum Mission { None, RampRush, CellSurge, WardBreak, GaleRun, RuneHunt, BoltRace }
    internal static readonly (Mission Kind, string Name, int Goal, int Seconds, int Award)[] Missions =
    {
        (Mission.RampRush, "RAMP RUSH", 2, 25, 30000),
        (Mission.CellSurge, "CELL SURGE", 20, 20, 25000),
        (Mission.WardBreak, "WARD BREAK", 3, 25, 30000),
        (Mission.GaleRun, "GALE RUN", 2, 25, 35000),
        (Mission.RuneHunt, "RUNE HUNT", 3, 25, 30000),
        // A hurry-up: the Skybridge is worth 60000, falling 2000 a second, until you make it or time runs out.
        (Mission.BoltRace, "BOLT RACE", 1, 20, 60000),
    };
    internal const int StormMasterAward = 100000, LoopAward = 3000;

    internal sealed class Player
    {
        public int Score, BallsLeft = BallsPerGame, BallNumber = 1, ExtraBalls;
        public int Locks, Tempests, Ramps;
        public bool LockLit = true, KickbackLit = true, EyeLit, ExtraGiven, MysteryLit, MissionLit;
        public int NextMission, MissionsDone, Loops;
        /// <summary>Storm level, 1 to 4: raised by storm-cell hits, it multiplies what the cells and spinner pay.</summary>
        public int StormLevel = 1, CellHits, Wards;
        public readonly bool[] Runes = new bool[3];
        public readonly bool[] Drops = new bool[3];
        public readonly bool[] Lanes = new bool[3];
    }

    private sealed class Seat
    {
        public bool Left, Right, Pull, Nudge;
        public bool NudgePressed;
        public bool? Lamp;
    }

    private readonly Func<double> clock;
    private readonly Random random;
    private double lastMs, remainder;
    private readonly Seat[] seats = { new(), new() };
    private int tick, phaseTick, saver, skillLane, chain, chainTicks, autoLaunch, autoLaunchTimer, eyeTicks, tiltTicks;
    private int saucerHold, saucerCool, rampsThisBall, runesThisBall, bumpsThisBall, bannerTicks;
    private int boltTicks, lastRampTick = -10000, combo, dropReset;
    private int missionTicks, missionProgress, lastInputTick;
    private readonly bool[] runeHunt = new bool[3];
    internal int SpinTicks;
    private PinBall? saucerBall;
    private bool skillArmed, wasPulling, saveAvailable;
    private readonly List<int> nudgeTicks = new();
    private string bannerText = "";
    private Color bannerColor = Color.White;

    public StormholdGame(int players = 1, Func<double>? clockMs = null, int? seed = null)
    {
        Players = Enumerable.Range(0, Math.Clamp(players, 1, 2)).Select(_ => new Player()).ToArray();
        clock = clockMs ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
        random = seed is { } s ? new Random(s) : new Random();
        lastMs = clock();
        CarryOverScores();
        var w = Table.World;
        w.PartHit = OnPart;
        w.BumperHit = OnBumper;
        w.RailExit = OnRailExit;
        w.AfterSubstep = AfterSubstep;
        NewBall();
    }

    internal readonly Table Table = new();
    internal readonly Player[] Players;
    internal int Current { get; private set; }
    internal Phase Stage { get; private set; }
    internal float Pull { get; private set; }
    internal int Multiplier { get; private set; } = 1;
    internal int Jackpot { get; private set; } = JackpotStart;
    internal bool Tempest { get; private set; }
    internal bool Eye => eyeTicks > 0;
    internal int EyeSecondsLeft => (eyeTicks + TicksPerSecond - 1) / TicksPerSecond;
    internal bool Tilted => tiltTicks > 0;
    internal bool Saving => saver > 0 && saveAvailable;
    internal int SkillLane => skillLane;
    internal int Tick => tick;
    internal List<PinBall> Balls => Table.World.Balls;
    internal PinBall? Lead => Balls.Count == 0 ? null : Balls.MaxBy(b => b.Y);
    internal Player Up => Players[Current];
    internal bool BoltLit => boltTicks > 0;
    internal Mission Running { get; private set; }
    internal int MissionProgress => missionProgress;
    internal int MissionSecondsLeft => (missionTicks + TicksPerSecond - 1) / TicksPerSecond;
    /// <summary>What the Bolt Race hurry-up is worth right now.</summary>
    internal int Hurry => Math.Max(10000, 60000 - (Missions[^1].Seconds * TicksPerSecond - missionTicks) * 2000 / TicksPerSecond / 1000 * 1000);
    /// <summary>The light show: the ball has sat on the plunger for a while with nobody touching anything.</summary>
    internal bool Attract => Stage == Phase.Plunge && tick - lastInputTick > AttractTicks;
    private const int AttractTicks = 10 * TicksPerSecond;
    internal bool ComboOpen => tick - lastRampTick < ComboTicks;
    private const int BoltTicks = 8 * TicksPerSecond, ComboTicks = 5 * TicksPerSecond, CellsPerLevel = 25;

    public GameOverState State { get; private set; }
    public int FinalScore => Players.Max(p => p.Score);
    public string HighScoreTitle => Players.Length == 1 ? "STORMHOLD 1P" : "STORMHOLD 2P";
    public string HighScoreKey => Players.Length == 1 ? "stormhold-1p" : "stormhold-2p";

    /// <summary>
    /// Stormhold replaced Card Sharp on the shelf. The first time it runs, it starts its tables from
    /// Card Sharp's, so the names already on the board stay there.
    /// </summary>
    private static void CarryOverScores()
    {
        foreach (var mode in new[] { "1p", "2p" })
        {
            try
            {
                var from = Path.Combine(HighScoreTable.Directory, $"card-sharp-{mode}.json");
                var to = Path.Combine(HighScoreTable.Directory, $"stormhold-{mode}.json");
                if (File.Exists(from) && !File.Exists(to)) File.Copy(from, to);
            }
            catch (Exception e)
            {
                Console.WriteLine($"Stormhold: couldn't carry over the Card Sharp {mode} scores: {e.Message}");
            }
        }
    }

    public void HandleInput(IPlayerConsole console) => Read(console, 0);
    public void Handle2PInput(IPlayerConsole console) => Read(console, 1);

    private void Read(IPlayerConsole console, int seat)
    {
        var s = seats[seat];
        var playing = seat < Players.Length;
        // The far player's stick is turned so that left is their own left.
        var stick = playing ? (seat == 0 ? console : new PlayerConsoleInversionDecorator(console)).ReadJoystick() : JoystickDirection.None;
        var buttons = playing ? console.ReadButtons() : Buttons.None;
        var green = buttons.IsGreenPushed();
        s.Left = green || stick.IsLeft();
        s.Right = green || stick.IsRight();
        s.Pull = stick.IsDown() || buttons.IsRedPushed() || buttons.IsBluePushed() || buttons.IsYellowPushed();
        var nudge = stick.IsUp();
        if (playing && (s.Left || s.Right || s.Pull || nudge)) lastInputTick = tick;
        s.NudgePressed |= nudge && !s.Nudge;
        s.Nudge = nudge;

        var mine = playing && seat == Current && Stage != Phase.Over;
        var lamp = mine && (Stage == Phase.Plunge ? tick % 40 < 24 : Stage == Phase.Play);
        if (s.Lamp == lamp && tick % 120 != 0) return;
        var plunge = mine && Stage == Phase.Plunge;
        console.LightButtons(plunge, lamp, plunge, plunge);
        s.Lamp = lamp;
    }

    public void Update()
    {
        var now = clock();
        var elapsed = now - lastMs;
        lastMs = now;
        // Resume a paused game where the players left it.
        remainder += elapsed > 250 ? StepMs : Math.Max(0, elapsed);
        var steps = 0;
        while (remainder + 1e-8 >= StepMs && steps++ < 6)
        {
            Step();
            remainder -= StepMs;
        }
        if (steps > 6) remainder = 0;
    }

    private void Step()
    {
        if (State != GameOverState.None) return;
        tick++;
        phaseTick++;
        StepEffects();
        if (bannerTicks > 0) bannerTicks--;
        if (chainTicks > 0 && --chainTicks == 0) chain = 0;
        if (dropReset > 0 && --dropReset == 0) ResetDrops();

        var seat = seats[Current];
        var live = Stage is Phase.Plunge or Phase.Play && !Tilted;
        Table.Left.Held = live && seat.Left;
        Table.Right.Held = live && seat.Right;
        // Lane change: a flipper press shifts the lit top lanes, to line a gap up with the ball.
        if (live && Stage == Phase.Play)
        {
            if (seat.Left && !leftWas) Shift(-1);
            if (seat.Right && !rightWas) Shift(1);
            // While a plunged ball is on its way up, the flippers also walk the skill-shot lane.
            if (skillArmed && seat.Left && !leftWas) skillLane = (skillLane + 2) % 3;
            if (skillArmed && seat.Right && !rightWas) skillLane = (skillLane + 1) % 3;
        }
        if (live && ((seat.Left && !leftWas) || (seat.Right && !rightWas))) Sfx.PlayVaried(Sfx.Flipper, 0.8f);
        (leftWas, rightWas) = (seat.Left, seat.Right);
        if (seat.NudgePressed && Stage == Phase.Play) Nudge();
        foreach (var s in seats) s.NudgePressed = false;

        switch (Stage)
        {
            case Phase.Plunge:
                Plunge(seat);
                Physics();
                break;
            case Phase.Play:
                Play();
                break;
            case Phase.Drained:
                Physics();
                if (phaseTick >= DrainTicks) NextBall();
                break;
            case Phase.Turn:
                if (phaseTick >= TurnTicks) Begin(Phase.Plunge);
                break;
        }
        FollowBall();
    }

    private bool leftWas, rightWas;
    private int lastSpinSfx;

    private void Physics()
    {
        for (var i = 0; i < Substeps; i++) Table.World.Step(Dt);
    }

    private void Plunge(Seat seat)
    {
        // The skill-shot lane walks along the top until the player starts to pull, then holds still.
        if (!wasPulling && phaseTick % 30 == 0) skillLane = (skillLane + 1) % 3;
        var b = Balls.FirstOrDefault(Table.InLane);
        if (b == null)
        {
            Balls.Add(b = new PinBall(Table.LaneX, Table.PlungerTop(0)));
        }
        b.Frozen = true;
        (b.X, b.Y, b.Vx, b.Vy, b.RollX, b.RollY) = (Table.LaneX, Table.PlungerTop(Pull), 0, 0, 0, 0);
        if (seat.Pull)
        {
            Pull = Math.Min(1, Pull + 1f / TicksPerSecond);
            wasPulling = true;
            return;
        }
        if (!wasPulling) return;
        wasPulling = false;
        Launch(b, Pull);
        Sfx.Play(StormholdSounds.Plunger, 0.7f + 0.3f * Pull);
        Pull = 0;
        skillArmed = true;
        // One save per ball: a launch after a save gets no second one.
        if (saveAvailable) saver = SaverTicks;
        Begin(Phase.Play);
    }

    /// <summary>The spring throws the ball up the lane. It starts sliding: its spin is still zero.</summary>
    private static void Launch(PinBall b, float pull)
    {
        b.Frozen = false;
        b.Y = Table.PlungerTop(0);
        b.Vx = b.RollX = b.RollY = 0;
        // Finer at the soft end, where the skill shot is aimed.
        b.Vy = -(900 + 2700 * MathF.Pow(pull, 1.5f));
    }

    private void Play()
    {
        if (saver > 0) saver--;
        if (tiltTicks > 0) tiltTicks--;
        if (boltTicks > 0) boltTicks--;
        if (Running != Mission.None && --missionTicks <= 0) FailMission();
        if (SpinTicks > 0) SpinTicks--;
        // A plunge that misses the top lanes misses the skill shot.
        if (skillArmed && phaseTick > 4 * TicksPerSecond) skillArmed = false;
        if (eyeTicks > 0 && --eyeTicks == 0) EndEye();
        if (saucerCool > 0) saucerCool--;
        if (saucerBall != null && --saucerHold <= 0) ReleaseSaucer();
        if (autoLaunch > 0 && --autoLaunchTimer <= 0 && !Balls.Any(b => Table.InLane(b) && b.Y > 700))
        {
            autoLaunch--;
            autoLaunchTimer = AutoLaunchTicks;
            var nb = new PinBall(Table.LaneX, Table.PlungerTop(0));
            Balls.Add(nb);
            Launch(nb, 0.75f + 0.25f * (float)random.NextDouble());
            Sfx.Play(StormholdSounds.Plunger, 0.8f);
        }
        var prev = Balls.Select(b => (b, b.Y)).ToList();
        Physics();
        foreach (var (b, y) in prev)
        {
            if (y < Table.RolloverY && b.Y >= Table.RolloverY && b.Vy > 0 && b.Rail == null) Rollover(b);
            if (b.Rail == null && (y - Table.SpinnerY) * (b.Y - Table.SpinnerY) < 0 && b.X > Table.SpinnerX0 && b.X < Table.SpinnerX1) Spin(b);
            if (b.Rail == null && y < Table.InlaneY && b.Y >= Table.InlaneY && b.Vy > 0 &&
                ((b.X > Table.InlaneX0 && b.X < Table.InlaneX1) || (b.X > 478 - Table.InlaneX1 && b.X < 478 - Table.InlaneX0))) Inlane();
            if (Up.KickbackLit && !Tilted && b.X > Table.KickZone.X0 && b.X < Table.KickZone.X1 && b.Y > Table.KickZone.Y0 && b.Y < Table.KickZone.Y1 && b.Vy > 0)
                Kickback(b);
        }

        // A ball resting on the plunger: in multiball it is fired again, alone it is the player's to shoot.
        foreach (var b in Balls.Where(b => Table.InLane(b) && !b.Frozen && b.Y >= Table.PlungerTop(0) - 0.5f && MathF.Abs(b.Vy) < 5).ToList())
        {
            if (Balls.Count + autoLaunch > 1) Launch(b, 0.85f);
            else
            {
                Pull = 0;
                Begin(Phase.Plunge);
                return;
            }
        }

        foreach (var b in Balls.Where(b => b.Y > Table.DrainY).ToList()) Drain(b);
    }

    private void AfterSubstep(PinBall b, float dt)
    {
        if (Table.InLane(b) && b.Y > Table.PlungerTop(Pull))
        {
            b.Y = Table.PlungerTop(Pull);
            if (b.Vy > 0) b.Vy = 0;
            b.Vx = b.RollX = 0;
            b.RollY = b.Vy;
        }
        if (saucerBall == null && saucerCool <= 0 && b.Rail == null && Stage == Phase.Play &&
            MathF.Abs(b.X - Table.Saucer.X) < Table.SaucerRadius && MathF.Abs(b.Y - Table.Saucer.Y) < Table.SaucerRadius &&
            Sq(b.X - Table.Saucer.X) + Sq(b.Y - Table.Saucer.Y) < Sq(Table.SaucerRadius) && b.Speed < 1300)
            CatchSaucer(b);
    }

    private static float Sq(float v) => v * v;

    private void FollowBall()
    {
        var view = Table.HeightPx - ViewHeight;
        var lead = Stage == Phase.Plunge ? null : Lead;
        var target = lead == null ? view : Math.Clamp(lead.Y * Table.PxPerMm - 34, 0, view);
        // The light show pans slowly up the table and back.
        if (Attract) target = view * (0.5f + 0.5f * MathF.Cos((tick - lastInputTick - AttractTicks) * MathF.PI / (8 * TicksPerSecond)));
        camera += (target - camera) * 0.15f;
    }

    // ----- scoring -----

    private void Score(int points) => Up.Score += Tilted ? 0 : points;

    private void Show(string text, Color color, int ticks = 90)
    {
        bannerText = text;
        bannerColor = color;
        bannerTicks = ticks;
    }

    private void OnPart(PinBall b, Capsule c, float speed)
    {
        switch (c.Kind)
        {
            case PartKind.Sling when speed > c.KickThreshold:
                Score(10);
                Sfx.PlayVaried(StormholdSounds.Sling);
                SlingFx(b, c);
                break;
            case PartKind.Target when c.Tag >= Table.DropTag:
                DropHit(c);
                break;
            case PartKind.Target when speed > 150:
                Score(1000);
                Sfx.Play(StormholdSounds.Target, pitch: 0.9f + c.Tag * 0.15f);
                RuneFx(c);
                if (Running == Mission.RuneHunt && !runeHunt[c.Tag])
                {
                    runeHunt[c.Tag] = true;
                    Progress(Mission.RuneHunt);
                }
                if (Up.Runes[c.Tag]) break;
                Up.Runes[c.Tag] = true;
                runesThisBall++;
                if (!Up.Runes.All(r => r)) break;
                Array.Clear(Up.Runes);
                Up.KickbackLit = true;
                Score(10000);
                Sfx.Play(Sfx.PowerUp, 0.8f);
                Show("RUNES 10000", RuneColor);
                break;
        }
    }

    private void OnBumper(PinBall b, Bumper p)
    {
        bumpsThisBall++;
        Progress(Mission.CellSurge);
        Score(Eye ? 1000 : 100 * Up.StormLevel);
        if (++Up.CellHits % CellsPerLevel == 0 && Up.StormLevel < 4)
        {
            Up.StormLevel++;
            Show($"STORM LEVEL {Up.StormLevel}", BoltColor);
        }
        if (Tempest) Jackpot += 500;
        Sfx.PlayVaried(Sfx.Bumper, 0.9f);
        BumperFx(p);
        chain++;
        chainTicks = 90;
        if (chain < 3) return;
        chain = 0;
        Score(2500);
        Sfx.Play(StormholdSounds.Thunder);
        ThunderclapFx(p);
        Show("THUNDERCLAP", BoltColor, 60);
    }

    private void OnRailExit(PinBall b, Rail r, bool made)
    {
        if (!made) return;
        if (r.Tag == Table.GaleTag)
        {
            Loop();
            return;
        }
        Progress(Mission.RampRush);
        if (Running == Mission.BoltRace) Progress(Mission.BoltRace);
        rampsThisBall++;
        Up.Ramps++;
        SkybridgeFx();
        Sfx.Play(StormholdSounds.Ramp);
        var times = BoltLit ? 2 : 1;
        if (ComboOpen)
        {
            combo++;
            Score(5000 * combo * times);
            Sfx.Play(Sfx.Combo, pitch: 0.9f + Math.Min(combo, 8) * 0.1f);
            Show($"COMBO {combo + 1}", Gold, 60);
        }
        else combo = 0;
        lastRampTick = tick;
        if (BoltLit) Score(5000);
        if (Eye)
        {
            Score(100000);
            Sfx.Play(Sfx.Bonus);
            Show("100000", Color.White);
        }
        else if (Tempest)
        {
            Score(Jackpot);
            Sfx.Play(Sfx.Bonus);
            Show("JACKPOT " + Jackpot, Gold);
            Jackpot += JackpotStep;
        }
        else
        {
            Score(5000);
            if (!Up.LockLit && !Up.EyeLit)
            {
                Up.LockLit = true;
                Sfx.Play(Sfx.Pickup);
                Show("LOCK IS LIT", Gold);
            }
            else Show("SKYBRIDGE", BoltColor, 60);
        }
        if (Up.Ramps == 6 && !Up.ExtraGiven)
        {
            Up.ExtraGiven = true;
            Up.ExtraBalls++;
            Sfx.Play(Sfx.ExtraLife);
            Show("EXTRA BALL", Color.LightGreen);
        }
    }

    private void Rollover(PinBall b)
    {
        for (var lane = 0; lane < 3; lane++)
        {
            if (MathF.Abs(b.X - Table.Lanes[lane]) >= 30) continue;
            Score(500);
            Sfx.Play(Sfx.Tick, 0.8f, 1 + lane * 0.15f);
            if (skillArmed)
            {
                skillArmed = false;
                if (lane == skillLane)
                {
                    Score(10000);
                    Sfx.Play(Sfx.Bonus);
                    Show("SKILL SHOT", BoltColor);
                }
            }
            Up.Lanes[lane] = true;
            if (!Up.Lanes.All(l => l)) return;
            Array.Clear(Up.Lanes);
            if (Multiplier < 5) Multiplier++;
            Score(5000);
            Sfx.Play(Sfx.Match);
            Show($"BONUS X{Multiplier}", Gold);
            LanesFx();
            return;
        }
    }

    private void Loop()
    {
        Up.Loops++;
        Progress(Mission.GaleRun);
        LoopFx();
        Sfx.Play(Sfx.Whoosh, 0.8f, 1.2f);
        if (ComboOpen)
        {
            combo++;
            Score(5000 * combo);
            Show($"COMBO {combo + 1}", Gold, 60);
        }
        else combo = 0;
        lastRampTick = tick;
        Score(LoopAward * Up.StormLevel);
        if (Tempest)
        {
            Jackpot += JackpotStep;
            Show("JACKPOT " + Jackpot, Gold, 50);
        }
        else if (!Up.MissionLit && Running == Mission.None && !Eye)
        {
            Up.MissionLit = true;
            Show("MISSION LIT", Gold);
        }
        else if (Running != Mission.GaleRun) Show("GALE LOOP", BoltColor, 50);
    }

    private void StartMission()
    {
        Up.MissionLit = false;
        var m = Missions[Up.NextMission];
        Running = m.Kind;
        missionTicks = m.Seconds * TicksPerSecond;
        missionProgress = 0;
        Array.Clear(runeHunt);
        Show(m.Name, Gold, 120);
        Sfx.Play(Sfx.PowerUp);
        MissionFx();
    }

    private void Progress(Mission kind)
    {
        if (Running != kind || Tilted) return;
        var m = Missions[Up.NextMission];
        if (++missionProgress < m.Goal) return;
        var award = kind == Mission.BoltRace ? Hurry : m.Award;
        Score(award);
        Running = Mission.None;
        Up.MissionsDone++;
        Up.NextMission = (Up.NextMission + 1) % Missions.Length;
        Sfx.Play(Sfx.LevelUp);
        MissionWonFx();
        if (Up.MissionsDone % Missions.Length == 0)
        {
            Score(StormMasterAward);
            Show("STORM MASTER", Color.White, 150);
        }
        else Show($"WON {award}", Gold, 120);
    }

    private void FailMission()
    {
        // The mission stays next in line, to try again.
        Running = Mission.None;
        Sfx.Play(Sfx.PowerDown);
        Show("MISSION FAILED", Color.Orange, 90);
    }

    private void Spin(PinBall b)
    {
        var spins = Math.Clamp((int)(b.Speed / 150), 1, 20);
        Score(100 * spins * Up.StormLevel);
        SpinTicks = Math.Min(90, SpinTicks + spins * 4);
        if (tick - lastSpinSfx >= 6)
        {
            lastSpinSfx = tick;
            Sfx.Play(StormholdSounds.Spinner, pitch: 0.9f + Math.Min(spins, 10) * 0.04f);
        }
    }

    private void Inlane()
    {
        Score(1000);
        if (!BoltLit) Show("BOLT SHOT", BoltColor, 50);
        boltTicks = BoltTicks;
        Sfx.Play(Sfx.Pickup, 0.6f, 1.2f);
    }

    private void DropHit(Capsule c)
    {
        var i = c.Tag - Table.DropTag;
        c.Active = false;
        Up.Drops[i] = true;
        Score(750);
        Progress(Mission.WardBreak);
        Sfx.Play(Sfx.Hit, 0.9f, 0.8f + i * 0.15f);
        DropFx(c);
        if (!Up.Drops.All(d => d)) return;
        Up.Wards++;
        Up.MysteryLit = true;
        Score(15000);
        Sfx.Play(Sfx.Match);
        Show("WARD 15000", RuneColor);
        // The player's bank is complete and starts again; the stones themselves rise after a moment.
        Array.Clear(Up.Drops);
        dropReset = 2 * TicksPerSecond;
    }

    private void ResetDrops()
    {
        for (var i = 0; i < 3; i++) Table.Drops[i].Active = !Up.Drops[i];
    }

    /// <summary>The bell tower's mystery award, lit by completing the ward stones.</summary>
    private void Mystery()
    {
        Up.MysteryLit = false;
        var roll = random.Next(20);
        switch (roll)
        {
            case 0 when !Up.ExtraGiven:
                Up.ExtraGiven = true;
                Up.ExtraBalls++;
                Show("EXTRA BALL", Color.LightGreen);
                break;
            case < 5:
                Up.LockLit = true;
                Show("LOCK IS LIT", Gold);
                break;
            case < 8:
                Up.KickbackLit = true;
                Score(5000);
                Show("KICKBACK LIT", Color.LightGreen);
                break;
            case < 11 when Multiplier < 5:
                Multiplier++;
                Show($"BONUS X{Multiplier}", Gold);
                break;
            case < 13 when Up.StormLevel < 4:
                Up.StormLevel++;
                Show($"STORM LEVEL {Up.StormLevel}", BoltColor);
                break;
            default:
                var award = new[] { 10000, 15000, 25000, 50000 }[random.Next(4)];
                Score(award);
                Show($"MYSTERY {award}", RuneColor);
                break;
        }
    }

    private void Shift(int by)
    {
        var l = Up.Lanes;
        var copy = (bool[])l.Clone();
        for (var i = 0; i < 3; i++) l[(i + by + 3) % 3] = copy[i];
    }

    private void Kickback(PinBall b)
    {
        Up.KickbackLit = false;
        b.X = 28;
        b.Vx = b.RollX = b.RollY = 0;
        b.Vy = -3400;
        Score(250);
        Show("KICKBACK", Color.LightGreen, 60);
        Sfx.Play(Sfx.Launch, 0.7f);
        KickbackFx();
    }

    private void CatchSaucer(PinBall b)
    {
        saucerBall = b;
        b.Frozen = true;
        (b.X, b.Y) = Table.Saucer;
        b.Vx = b.Vy = b.RollX = b.RollY = 0;
        saucerHold = SaucerHoldTicks;
        Sfx.Play(StormholdSounds.Toll);
        TollFx();
        if (Eye || Tempest)
        {
            Score(5000);
            saucerHold = 30;
            return;
        }
        if (Up.EyeLit)
        {
            Up.EyeLit = false;
            StartEye();
            return;
        }
        if (!Up.LockLit)
        {
            if (Up.MissionLit && Running == Mission.None) StartMission();
            else if (Up.MysteryLit) Mystery();
            else Score(1500);
            return;
        }
        Up.LockLit = false;
        Up.Locks++;
        Score(25000);
        if (Up.Locks < 3)
        {
            Show($"LOCK {Up.Locks}", Gold);
            return;
        }
        Up.Locks = 0;
        StartTempest();
    }

    private void ReleaseSaucer()
    {
        var b = saucerBall!;
        saucerBall = null;
        saucerCool = 30;
        b.Frozen = false;
        var dx = 240 - b.X;
        var dy = 340 - b.Y;
        var l = MathF.Sqrt(dx * dx + dy * dy);
        b.Vx = b.RollX = dx / l * 1700 + (float)(random.NextDouble() - 0.5) * 200;
        b.Vy = b.RollY = dy / l * 1700;
        Sfx.Play(Sfx.HeavyShot, 0.8f);
        SaucerKickFx(b);
    }

    private void StartTempest()
    {
        Tempest = true;
        Jackpot = JackpotStart;
        autoLaunch = 2;
        autoLaunchTimer = 20;
        saver = SaverTicks;
        saveAvailable = true;
        Sfx.Play(Sfx.Warning);
        Show("TEMPEST", BoltColor, 120);
        TempestFx();
    }

    private void EndTempest()
    {
        Tempest = false;
        autoLaunch = 0;
        Sfx.Play(Sfx.PowerDown);
        Up.Tempests++;
        if (Up.Tempests % 2 == 0)
        {
            Up.EyeLit = true;
            Show("EYE IS LIT", RuneColor);
        }
        else Show("TEMPEST OVER", BoltColor, 60);
    }

    private void StartEye()
    {
        eyeTicks = EyeTicks;
        Sfx.Play(Sfx.BigClear, 0.8f);
        Show("EYE OF STORM", Color.White, 120);
        EyeFx();
    }

    private void EndEye()
    {
        eyeTicks = 0;
        Sfx.Play(Sfx.PowerDown);
        Show("STORM PASSES", RuneColor);
        EyeEndFx();
    }

    private void Nudge()
    {
        if (Tilted) return;
        foreach (var b in Balls.Where(b => !b.Frozen && b.Rail == null))
        {
            b.Vy -= 260;
            b.Vx += (float)(random.NextDouble() - 0.5) * 300;
        }
        Sfx.Play(Sfx.Thud, 0.6f);
        NudgeFx();
        nudgeTicks.RemoveAll(t => tick - t > 210);
        nudgeTicks.Add(tick);
        if (nudgeTicks.Count >= 3)
        {
            nudgeTicks.Clear();
            tiltTicks = int.MaxValue;
            saver = 0;
            Up.KickbackLit = false;
            Sfx.Play(Sfx.Alarm);
            Show("TILT", Color.Red, 240);
        }
        else if (nudgeTicks.Count == 2) Show("DANGER", Color.Orange, 60);
    }

    private void Drain(PinBall b)
    {
        Balls.Remove(b);
        if (b == saucerBall) saucerBall = null;
        if (Saving && !Tilted)
        {
            Sfx.Play(Sfx.PowerUp, 0.8f);
            if (Tempest || Balls.Count > 0)
            {
                autoLaunch++;
                autoLaunchTimer = Math.Min(autoLaunchTimer, 10);
                Show("BALL SAVED", Color.LightGreen, 50);
                return;
            }
            // One save per ball: put it back on the plunger.
            Show("BALL SAVED", Color.LightGreen);
            saver = 0;
            saveAvailable = false;
            Pull = 0;
            Begin(Phase.Plunge);
            return;
        }
        Sfx.Play(Sfx.Drain, Balls.Count > 0 ? 0.6f : 1);
        if (Tempest && Balls.Count + autoLaunch <= 1)
        {
            EndTempest();
            return;
        }
        if (Balls.Count > 0 || autoLaunch > 0) return;
        if (Tempest) EndTempest();
        if (Eye) EndEye();
        var bonus = Tilted ? 0 : (2000 * rampsThisBall + 500 * runesThisBall + 20 * bumpsThisBall + 3000 * Up.Wards) * Multiplier;
        Score(bonus);
        Show(Tilted ? "TILT" : $"BONUS {bonus}", Gold);
        Begin(Phase.Drained);
    }

    private void NextBall()
    {
        tiltTicks = 0;
        if (Up.ExtraBalls > 0)
        {
            Up.ExtraBalls--;
            NewBall();
            Show("SHOOT AGAIN", Color.LightGreen);
            Begin(Phase.Plunge);
            return;
        }
        Up.BallsLeft--;
        if (Up.BallsLeft > 0) Up.BallNumber++;
        var next = Enumerable.Range(1, Players.Length).Select(i => (Current + i) % Players.Length)
            .FirstOrDefault(i => Players[i].BallsLeft > 0, -1);
        if (next < 0)
        {
            Stage = Phase.Over;
            State = Players.Length == 1 ? GameOverState.ScoreComplete
                : Players[0].Score == Players[1].Score ? GameOverState.Draw
                : Players[0].Score > Players[1].Score ? GameOverState.Player1Wins : GameOverState.Player2Wins;
            return;
        }
        var turnChanges = next != Current;
        Current = next;
        NewBall();
        if (turnChanges)
        {
            Show($"PLAYER {Current + 1}", Current == 0 ? P1Color : P2Color, TurnTicks);
            Begin(Phase.Turn);
        }
        else Begin(Phase.Plunge);
    }

    /// <summary>A fresh ball on the plunger, with the table set the way this player left it.</summary>
    private void NewBall()
    {
        Balls.Clear();
        Balls.Add(new PinBall(Table.LaneX, Table.PlungerTop(0)) { Frozen = true });
        saucerBall = null;
        Multiplier = 1;
        rampsThisBall = runesThisBall = bumpsThisBall = 0;
        saver = 0;
        saveAvailable = true;
        Pull = 0;
        wasPulling = false;
        skillArmed = false;
        boltTicks = 0;
        Running = Mission.None;
        combo = 0;
        lastRampTick = -10000;
        dropReset = 0;
        for (var i = 0; i < 3; i++) Table.Drops[i].Active = !Up.Drops[i];
        autoLaunch = 0;
        Tempest = false;
        eyeTicks = 0;
        tiltTicks = 0;
        camera = Table.HeightPx - ViewHeight;
    }

    private void Begin(Phase phase)
    {
        Stage = phase;
        phaseTick = 0;
    }
}
