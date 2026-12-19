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
/// where the jackpot sits on one lit shot at a time and three jackpots light a super jackpot at the tower.
/// The Gale loop and the ward stones light a mission; at the tower the player picks one of six shot modes,
/// in which the table dims and the shot to make chases. After two Tempests the tower lights Eye of the Storm.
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

    /// <summary>
    /// Missions are shot modes. A Gale loop or a full bank of ward stones lights one; at the bell tower the
    /// player picks which (flippers to choose, any button to start). While one runs, the table dims and the
    /// shots that count chase. Each mode is a different classic pattern.
    /// </summary>
    internal enum Mission { None, RampRush, GaleRun, RuneHunt, WardBreak, CellSurge, BoltRace }
    internal static readonly (Mission Kind, string Name, string Hint, int Seconds, int Award)[] Missions =
    {
        // Hurry-up: only the Skybridge counts, worth 50000 falling 2000 a second (the award column is unused).
        (Mission.RampRush, "RAMP RUSH", "HURRY", 25, 50000),
        // Roving shot: the lit shot hops between Skybridge, Gale and tower; three hits while lit.
        (Mission.GaleRun, "GALE RUN", "ROVING", 30, 60000),
        // Sequence: the runes top to bottom, a wrong rune starts again; then the Gale loop collects.
        (Mission.RuneHunt, "RUNE HUNT", "ORDER", 30, 50000),
        // Siege: Skybridge, Gale and the ward stones all lit, each goes dark when made; then the tower collects.
        (Mission.WardBreak, "WARD BREAK", "SIEGE", 35, 75000),
        // Frenzy: cells and spinner pay ten times into a pot for 15 s; then the Skybridge collects it.
        (Mission.CellSurge, "CELL SURGE", "FRENZY", 15, 30000),
        // Chain: Skybridge, Gale, tower, Skybridge, each within 8 s of the last, each worth more.
        (Mission.BoltRace, "BOLT RACE", "CHAIN", 40, 60000),
    };
    /// <summary>The shots a mode or a jackpot can light.</summary>
    internal enum Shot { Skybridge, Gale, Tower, Wards, Rune0, Rune1, Rune2, Sky }
    internal const int ShotCount = 8;
    internal const int StormMasterAward = 250000, DropAward = 250;
    internal const int RoveTicks = 4 * TicksPerSecond, ChainTicks = 8 * TicksPerSecond, FrenzyCollectTicks = 10 * TicksPerSecond;
    internal const int SelectTicks = 10 * TicksPerSecond;

    internal sealed class Player
    {
        public int Score, BallsLeft = BallsPerGame, BallNumber = 1, ExtraBalls;
        public int Locks, Tempests, Ramps;
        public bool LockLit = true, KickbackLit = true, EyeLit, ExtraGiven, MysteryLit, MissionLit;
        public int MissionsDone, Loops;
        /// <summary>Storm Masters and Eyes of the Storm since the last Stormbreak: one of each lights it.</summary>
        public int StormMasters, EyesDone;
        /// <summary>The modes this player has won since their last Storm Master.</summary>
        public readonly bool[] ModesWon = new bool[Missions.Length];
        /// <summary>Storm level, 1 to 4: raised by winning modes (and the mystery), it multiplies what the cells and spinner pay.</summary>
        public int StormLevel = 1, CellHits, Wards;
        public readonly bool[] Runes = new bool[3];
        public readonly bool[] Drops = new bool[3];
        public readonly bool[] Lanes = new bool[3];
    }

    private sealed class Seat
    {
        public bool Left, Right, Pull, Nudge, Action;
        public bool NudgePressed, ActionPressed;
        /// <summary>Which way a nudge pushes: -1 toward the left flipper's side, 1 the right's, 0 straight up.</summary>
        public int NudgeDir;
        public int? Lamp;
    }

    private readonly Func<double> clock;
    private readonly Random random;
    private readonly MusicLoop music = new();
    private double lastMs, remainder;
    private readonly Seat[] seats = { new(), new() };
    private int tick, phaseTick, saver, skillLane, chain, chainTicks, autoLaunch, autoLaunchTimer, eyeTicks, tiltTicks;
    private int saucerHold, saucerCool, rampsThisBall, runesThisBall, bumpsThisBall, bannerTicks;
    private int boltTicks, lastRampTick = -10000, combo, dropReset;
    private int missionTicks, missionProgress, lastInputTick, modeTick, stepTicks, roveIndex, frenzyPot, wardsThisBall, loopsThisBall;
    /// <summary>The shots that count in the running mode; drawn as chasing arrows.</summary>
    private readonly bool[] modeLit = new bool[ShotCount];
    private int missionIndex = -1;
    /// <summary>Choosing a mode at the tower: the index on show, or -1.</summary>
    private int selecting = -1, selectTicks;
    /// <summary>Tempest: the shot that carries the jackpot, how many jackpots so far, whether the super is lit at the tower.</summary>
    private Shot jackpotShot = Shot.Skybridge;
    private int jackpots;
    private bool superLit, addABallUsed;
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
        var nudge = stick.IsUp();
        // Up on the stick is a nudge; up-left and up-right push that way, so they don't flip.
        s.Left = green || (stick.IsLeft() && !nudge);
        s.Right = green || (stick.IsRight() && !nudge);
        var other = buttons.IsRedPushed() || buttons.IsBluePushed() || buttons.IsYellowPushed();
        // Red, blue and yellow pull the plunger; in play they are the action button, used for choices.
        s.Pull = stick.IsDown() || other;
        if (playing && (s.Left || s.Right || s.Pull || nudge)) lastInputTick = tick;
        if (nudge && !s.Nudge) s.NudgeDir = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        s.NudgePressed |= nudge && !s.Nudge;
        s.Nudge = nudge;
        s.ActionPressed |= other && !s.Action;
        s.Action = other;

        var mine = playing && seat == Current && Stage != Phase.Over;
        var plunge = mine && Stage == Phase.Plunge;
        // The flipper button is lit in play; the action buttons light only when there's a choice to make.
        var flippers = mine && (plunge ? tick % 40 < 24 : Stage == Phase.Play);
        var action = plunge || (mine && Choosing && tick % 20 < 12);
        var lamp = (flippers ? 1 : 0) | (action ? 2 : 0);
        if (s.Lamp == lamp && tick % 120 != 0) return;
        console.LightButtons(action, flippers, action, action);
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
        PlayMusic();
    }

    /// <summary>Soft between balls, quiet when nobody's there or the table's tilted; missions, the Vault and Storm Surge pick it up, multiball more.</summary>
    private void PlayMusic()
    {
        if (Stage == Phase.Over || State != GameOverState.None || Tilted || Attract) return;
        if (Stage != Phase.Play) music.Play(StormholdMusic.Castle, 0, 0.4f);
        else if (Stormbreak) music.Play(StormholdMusic.Stormbreak);
        else music.Play(StormholdMusic.Castle, Tempest ? 2 : Running != Mission.None || Eye || VaultOpen || Surge ? 1 : 0);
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
        StepTable();

        var seat = seats[Current];
        var live = Stage is Phase.Plunge or Phase.Play && !Tilted;
        Table.Left.Held = live && seat.Left;
        Table.Right.Held = live && seat.Right;
        Table.Upper.Held = live && seat.Left;
        var leftPressed = seat.Left && !leftWas;
        var rightPressed = seat.Right && !rightWas;
        // Choosing a mode at the tower: the flippers scroll, a button (or the clock) picks.
        if (gambleOffer > 0 && Stage == Phase.Play) StepGambleChoice(seat, leftPressed, rightPressed);
        else if (selecting >= 0 && Stage == Phase.Play) StepSelect(seat, leftPressed, rightPressed);
        // Lane change: a flipper press shifts the lit top lanes, to line a gap up with the ball.
        else if (live && Stage == Phase.Play)
        {
            if (seat.Left && !leftWas) Shift(-1);
            if (seat.Right && !rightWas) Shift(1);
            // While a plunged ball is on its way up, the flippers also walk the skill-shot lane.
            if (skillArmed && seat.Left && !leftWas) skillLane = (skillLane + 2) % 3;
            if (skillArmed && seat.Right && !rightWas) skillLane = (skillLane + 1) % 3;
        }
        if (live && ((seat.Left && !leftWas) || (seat.Right && !rightWas))) Sfx.PlayVaried(Sfx.Flipper, 0.8f);
        (leftWas, rightWas) = (seat.Left, seat.Right);
        if (seat.NudgePressed && Stage == Phase.Play) Nudge(seat.NudgeDir);
        foreach (var s in seats) s.NudgePressed = s.ActionPressed = false;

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
                CountBonus();
                if (phaseTick >= DrainTicks + (bonusTotal > 0 ? 60 : 0)) NextBall();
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
        // Holding the left flipper through the plunge arms the super skill shot: a Skybridge in six seconds.
        if (seat.Left)
        {
            superSkillTicks = SuperSkillTicks;
            Show("SUPER SKILL", Color.White, 50);
        }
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
        // The clocks stand still while the player is choosing.
        if (!Choosing)
        {
            StepMode();
            StepSkill();
        }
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
        if (Stage != Phase.Play) return;
        WatchUpper(b);
        if (InVault(b)) CatchVault(b);
        else if (MagnetCatches(b)) Grab(b);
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

    /// <summary>Every award goes through here. The sim can keep a ledger of where points come from.</summary>
    internal static Dictionary<string, long>? Ledger;

    private void Score(int points, [System.Runtime.CompilerServices.CallerMemberName] string source = "")
    {
        if (Tilted) return;
        // Storm Surge doubles everything.
        if (Surge) points *= 2;
        Up.Score += points;
        if (Ledger != null) Ledger[source] = Ledger.GetValueOrDefault(source) + points;
    }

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
                LadderShot(Shot.Rune0 + c.Tag);
                Sfx.Play(StormholdSounds.Target, pitch: 0.9f + c.Tag * 0.15f);
                RuneFx(c);
                ModeShot(Shot.Rune0 + c.Tag);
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
        Up.CellHits++;
        var points = Eye ? 1000 : 100 * Up.StormLevel;
        Score(points);
        if (Frenzy) frenzyPot += 10 * points;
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
        rampsThisBall++;
        Up.Ramps++;
        SkybridgeFx();
        Sfx.Play(StormholdSounds.Ramp);
        LadderShot(Shot.Skybridge);
        if (BoltLit) Score(5000);
        var moded = ModeShot(Shot.Skybridge);
        if (stormbreak) StormbreakShot(Shot.Skybridge);
        else if (Eye)
        {
            Score(100000);
            Sfx.Play(Sfx.Bonus);
            Show("100000", Color.White);
        }
        else if (Tempest) TempestShot(Shot.Skybridge);
        else
        {
            if (!Up.LockLit && !Up.EyeLit)
            {
                Up.LockLit = true;
                Sfx.Play(Sfx.Pickup);
                if (!moded) Show("LOCK IS LIT", Gold);
            }
            else if (!moded) Show("SKYBRIDGE", BoltColor, 60);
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
        loopsThisBall++;
        LoopFx();
        Sfx.Play(Sfx.Whoosh, 0.8f, 1.2f);
        // The loop is the easier shot, so its ladder climbs to less than the Skybridge's.
        LadderShot(Shot.Gale);
        if (ModeShot(Shot.Gale)) return;
        if (stormbreak)
        {
            StormbreakShot(Shot.Gale);
            return;
        }
        if (Tempest)
        {
            TempestShot(Shot.Gale);
            return;
        }
        if (LightMission()) return;
        Show("GALE LOOP", BoltColor, 50);
    }

    /// <summary>Lights a mission at the tower if none is lit or running. False if there was nothing to light.</summary>
    private bool LightMission()
    {
        if (Up.MissionLit || Running != Mission.None || Eye || Tempest) return false;
        Up.MissionLit = true;
        Sfx.Play(Sfx.Pickup, 0.7f);
        Show("MISSION LIT", Gold);
        return true;
    }

    // ----- shot modes -----

    internal bool Frenzy => Running == Mission.CellSurge && stepTicks > 0;
    internal int FrenzyPot => frenzyPot;
    internal bool ModeLit(Shot s) => Running != Mission.None && modeLit[(int)s];
    internal int Selecting => selecting;
    internal int SelectSecondsLeft => (selectTicks + TicksPerSecond - 1) / TicksPerSecond;
    internal int ModeStep => missionProgress;
    private static readonly Shot[] Rove = { Shot.Skybridge, Shot.Gale, Shot.Tower };
    private static readonly Shot[] ChainPath = { Shot.Skybridge, Shot.Gale, Shot.Tower, Shot.Skybridge };

    private void Light(params Shot[] shots)
    {
        Array.Clear(modeLit);
        foreach (var s in shots) modeLit[(int)s] = true;
    }

    /// <summary>The ball sits in the tower while the player picks a mode they haven't won yet.</summary>
    private void BeginSelect()
    {
        Up.MissionLit = false;
        selecting = NextUnwon(-1, 1);
        selectTicks = SelectTicks;
        saucerHold = int.MaxValue;
        Sfx.Play(Sfx.Select);
        MissionFx();
    }

    private int NextUnwon(int from, int step)
    {
        for (var k = 1; k <= Missions.Length; k++)
        {
            var i = ((from + step * k) % Missions.Length + Missions.Length) % Missions.Length;
            if (!Up.ModesWon[i]) return i;
        }
        return 0;
    }

    private void StepSelect(Seat seat, bool leftPressed, bool rightPressed)
    {
        if (leftPressed) { selecting = NextUnwon(selecting, -1); Sfx.Play(Sfx.Tick, 0.7f, 0.9f); }
        if (rightPressed) { selecting = NextUnwon(selecting, 1); Sfx.Play(Sfx.Tick, 0.7f, 1.1f); }
        if (seat.ActionPressed || --selectTicks <= 0)
        {
            StartMission(selecting);
            selecting = -1;
            saucerHold = 30;
        }
    }

    private void StartMission(int index)
    {
        Up.MissionLit = false;
        missionIndex = index;
        var m = Missions[index];
        Running = m.Kind;
        missionTicks = m.Seconds * TicksPerSecond;
        missionProgress = 0;
        modeTick = 0;
        stepTicks = 0;
        frenzyPot = 0;
        switch (m.Kind)
        {
            case Mission.RampRush: Light(Shot.Skybridge); break;
            case Mission.GaleRun:
                roveIndex = 0;
                stepTicks = RoveTicks;
                Light(Rove[0]);
                break;
            case Mission.RuneHunt: Light(Shot.Rune0); break;
            case Mission.WardBreak: Light(Shot.Skybridge, Shot.Gale, Shot.Wards); break;
            case Mission.CellSurge:
                // The frenzy runs on stepTicks; the mission clock then becomes the collect window.
                stepTicks = m.Seconds * TicksPerSecond;
                missionTicks = stepTicks + FrenzyCollectTicks;
                Array.Clear(modeLit);
                break;
            case Mission.BoltRace:
                stepTicks = ChainTicks;
                Light(ChainPath[0]);
                break;
        }
        Show(m.Name, Gold, 120);
        Sfx.Play(Sfx.PowerUp);
    }

    /// <summary>Timers that move a mode along: the roving shot hops, a broken chain restarts, a frenzy ends.</summary>
    private void StepMode()
    {
        if (Running == Mission.None) return;
        modeTick++;
        if (stepTicks > 0 && --stepTicks == 0)
        {
            switch (Running)
            {
                case Mission.GaleRun:
                    roveIndex = (roveIndex + 1) % Rove.Length;
                    Light(Rove[roveIndex]);
                    stepTicks = RoveTicks;
                    Sfx.Play(Sfx.Tick, 0.6f, 1.3f);
                    break;
                case Mission.BoltRace:
                    if (missionProgress > 0) Show("CHAIN BROKEN", Color.Orange, 60);
                    missionProgress = 0;
                    Light(ChainPath[0]);
                    stepTicks = ChainTicks;
                    break;
                case Mission.CellSurge:
                    Light(Shot.Skybridge);
                    Sfx.Play(Sfx.Warning, 0.6f);
                    Show($"COLLECT {frenzyPot / 1000}K", Gold, 90);
                    break;
            }
        }
        if (--missionTicks <= 0) FailMission();
    }

    /// <summary>What the Ramp Rush hurry-up is worth right now.</summary>
    internal int Hurry => Math.Max(10000, (50000 - modeTick * 2000 / TicksPerSecond) / 1000 * 1000);

    /// <summary>A shot was made. True if the running mode counted it.</summary>
    private bool ModeShot(Shot s)
    {
        if (Running == Mission.None || Tilted || !modeLit[(int)s]) return WrongRune(s);
        var award = Missions[missionIndex].Award;
        ShotMadeFx(s);
        switch (Running)
        {
            case Mission.RampRush:
                WinMission(Hurry, s);
                break;
            case Mission.GaleRun:
                if (++missionProgress >= 3) { WinMission(award, s); break; }
                Score(5000);
                roveIndex = (roveIndex + 1) % Rove.Length;
                Light(Rove[roveIndex]);
                stepTicks = RoveTicks;
                Show($"{3 - missionProgress} MORE", RuneColor, 50);
                break;
            case Mission.RuneHunt:
                if (s == Shot.Gale) { WinMission(award, s); break; }
                Score(5000);
                if (++missionProgress < 3)
                {
                    Light(Shot.Rune0 + missionProgress);
                    Show($"RUNE {missionProgress + 1}", RuneColor, 50);
                }
                else
                {
                    Light(Shot.Gale);
                    Show("SHOOT GALE", Gold, 70);
                }
                break;
            case Mission.WardBreak:
                if (s == Shot.Tower) { WinMission(award, s); break; }
                Score(5000);
                modeLit[(int)s] = false;
                missionProgress++;
                if (!modeLit.Any(l => l))
                {
                    Light(Shot.Tower);
                    Show("TO THE TOWER", Gold, 70);
                }
                else Show($"{3 - missionProgress} MORE", RuneColor, 50);
                break;
            case Mission.CellSurge:
                WinMission(frenzyPot + award, s);
                break;
            case Mission.BoltRace:
                missionProgress++;
                Score(10000 * missionProgress);
                if (missionProgress >= ChainPath.Length) { WinMission(award, s); break; }
                Light(ChainPath[missionProgress]);
                stepTicks = ChainTicks;
                Show($"CHAIN {missionProgress}", Gold, 50);
                break;
        }
        return true;
    }

    /// <summary>Rune Hunt is a sequence: a rune out of order starts it again.</summary>
    private bool WrongRune(Shot s)
    {
        if (Running != Mission.RuneHunt || s < Shot.Rune0 || missionProgress >= 3 || Tilted) return false;
        if (missionProgress == 0) return false;
        missionProgress = 0;
        Light(Shot.Rune0);
        Sfx.Play(Sfx.Error, 0.6f);
        Show("FROM THE TOP", Color.Orange, 50);
        return true;
    }

    private void WinMission(int award, Shot last)
    {
        Score(award);
        StartHurry(last);
        Running = Mission.None;
        Array.Clear(modeLit);
        Up.ModesWon[missionIndex] = true;
        Up.MissionsDone++;
        if (Up.StormLevel < 4) Up.StormLevel++;
        Sfx.Play(Sfx.LevelUp);
        MissionWonFx();
        if (Up.ModesWon.All(w => w))
        {
            Array.Clear(Up.ModesWon);
            Score(StormMasterAward);
            Up.StormMasters++;
            Show("STORM MASTER", Color.White, 150);
        }
        else Show($"WON {award / 1000}K", Gold, 120);
    }

    private void FailMission()
    {
        // Time's up: what was made pays a little, and the mode can be picked again.
        var consolation = Running == Mission.CellSurge ? frenzyPot / 4 : 2500 * missionProgress;
        if (Running != Mission.BoltRace) Score(consolation);
        Running = Mission.None;
        Array.Clear(modeLit);
        Sfx.Play(Sfx.PowerDown);
        Show("MODE OVER", Color.Orange, 90);
    }

    // ----- Tempest: the jackpot moves -----

    private static readonly Shot[] JackpotShots = { Shot.Skybridge, Shot.Gale, Shot.Tower, Shot.Wards };
    internal const int SuperTimes = 3;
    internal Shot JackpotShot => jackpotShot;
    internal bool SuperLit => superLit;

    /// <summary>A major shot in Tempest: the jackpot if it's the lit one, else it builds the jackpot.</summary>
    private void TempestShot(Shot s)
    {
        if (s == Shot.Tower && superLit)
        {
            superLit = false;
            jackpots = 0;
            Score(Jackpot * SuperTimes);
            Sfx.Play(Sfx.BigClear);
            Show("SUPER " + Jackpot * SuperTimes / 1000 + "K", Color.White, 120);
            SuperFx();
            return;
        }
        if (s == Shot.Gale && !addABallUsed)
        {
            addABallUsed = true;
            autoLaunch++;
            autoLaunchTimer = Math.Min(autoLaunchTimer, 20);
            Sfx.Play(Sfx.ExtraLife, 0.8f);
            Show("ADD A BALL", Color.LightGreen, 70);
        }
        if (s != jackpotShot)
        {
            Score(5000);
            Jackpot += 1000;
            return;
        }
        Score(Jackpot);
        Sfx.Play(Sfx.Bonus);
        Show("JACKPOT " + Jackpot / 1000 + "K", Gold);
        Jackpot += JackpotStep;
        var next = JackpotShots.Where(x => x != s && !(x == Shot.Tower && superLit)).ToArray();
        jackpotShot = next[random.Next(next.Length)];
        if (++jackpots == 3 && !superLit)
        {
            superLit = true;
            if (jackpotShot == Shot.Tower) jackpotShot = Shot.Skybridge;
            Sfx.Play(Sfx.Warning, 0.7f);
            Show("SUPER AT TOWER", Color.White, 90);
        }
    }

    // ----- the rest of the table -----

    private void Spin(PinBall b)
    {
        var spins = Math.Clamp((int)(b.Speed / 150), 1, 20);
        var points = 100 * spins * Up.StormLevel;
        Score(points);
        if (Frenzy) frenzyPot += 10 * points;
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
        Score(DropAward);
        Sfx.Play(Sfx.Hit, 0.9f, 0.8f + i * 0.15f);
        DropFx(c);
        if (ModeShot(Shot.Wards)) { }
        else if (stormbreak) StormbreakShot(Shot.Wards);
        else if (Tempest) TempestShot(Shot.Wards);
        if (!Up.Drops.All(d => d)) return;
        Up.Wards++;
        wardsThisBall++;
        LadderShot(Shot.Wards);
        Sfx.Play(Sfx.Match);
        // A full bank lights a mission if none is waiting, else the mystery.
        if (!LightMission())
        {
            Up.MysteryLit = true;
            Show("WARDS DOWN", RuneColor);
        }
        // The player's bank is complete and starts again. The stones stay down while the Vault behind them is
        // open; if it already is, they rise after a moment.
        Array.Clear(Up.Drops);
        if (!vaultOpen && Stage == Phase.Play) OpenVault();
        else dropReset = 2 * TicksPerSecond;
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
                var award = new[] { 10000, 15000, 25000 }[random.Next(3)];
                Show($"MYSTERY {award}", RuneColor);
                if (Balls.Count == 1 && saucerBall != null) OfferGamble(award);
                else Score(award);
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

    /// <summary>Whether the tower has something for the next ball that lands in it: the lock trail lights for it.</summary>
    internal bool TowerLit => Running != Mission.None ? modeLit[(int)Shot.Tower]
        : Tempest ? superLit || jackpotShot == Shot.Tower
        : !Eye && (StormbreakLit || Up.EyeLit || Up.LockLit || Up.MissionLit || Up.MysteryLit);

    private void CatchSaucer(PinBall b)
    {
        saucerBall = b;
        b.Frozen = true;
        (b.X, b.Y) = Table.Saucer;
        b.Vx = b.Vy = b.RollX = b.RollY = 0;
        saucerHold = SaucerHoldTicks;
        Sfx.Play(StormholdSounds.Toll);
        TollFx();
        LadderShot(Shot.Tower);
        if (stormbreak)
        {
            StormbreakShot(Shot.Tower);
            saucerHold = 30;
            return;
        }
        if (Running != Mission.None)
        {
            // In a mode the tower only serves the mode; a lock waits for later.
            ModeShot(Shot.Tower);
            saucerHold = 30;
            return;
        }
        if (StormbreakLit && Balls.Count == 1)
        {
            saucerHold = 90;
            StartStormbreak();
            return;
        }
        if (Eye || Tempest)
        {
            if (Tempest) TempestShot(Shot.Tower);
            else Score(5000);
            saucerHold = 30;
            return;
        }
        if (Up.EyeLit)
        {
            Up.EyeLit = false;
            StartEye();
            return;
        }
        // A mission comes before the lock, which stays lit for the next visit.
        if (Up.MissionLit && Balls.Count == 1)
        {
            BeginSelect();
            return;
        }
        if (!Up.LockLit)
        {
            if (Up.MysteryLit) Mystery();
            return;
        }
        AwardLock(gamble: Balls.Count == 1);
    }

    /// <summary>A lock at the tower. The third starts Tempest.</summary>
    private void AwardLock(bool gamble)
    {
        Up.LockLit = false;
        Up.Locks++;
        if (Up.Locks < 3)
        {
            Show($"LOCK {Up.Locks}", Gold);
            // The lock's award can be taken, or risked on the Skybridge for double.
            if (gamble) OfferGamble(25000);
            else Score(25000);
            return;
        }
        Score(25000);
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
        if (stormbreak) return;
        if (Running != Mission.None) FailMission();
        Tempest = true;
        Jackpot = JackpotStart;
        jackpotShot = Shot.Skybridge;
        jackpots = 0;
        superLit = false;
        addABallUsed = false;
        autoLaunch = 2;
        autoLaunchTimer = 20;
        saver = SaverTicks;
        saveAvailable = true;
        Sfx.Play(Sfx.Warning);
        Show("TEMPEST", BoltColor, 120);
        sweepTicks = 90;
        TempestFx();
    }

    private void EndTempest()
    {
        Tempest = false;
        superLit = false;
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

    internal void StartEye()
    {
        eyeTicks = EyeTicks;
        Sfx.Play(Sfx.BigClear, 0.8f);
        Show("EYE OF STORM", Color.White, 120);
        EyeFx();
    }

    private void EndEye()
    {
        eyeTicks = 0;
        Up.EyesDone++;
        if (magnetBall != null) Fling();
        Sfx.Play(Sfx.PowerDown);
        Show("STORM PASSES", RuneColor);
        EyeEndFx();
    }

    /// <summary>
    /// A bump of the cabinet. Straight up lifts every free ball a little; up-left or up-right shoves it toward
    /// that side, which is how a player saves a ball heading for an outlane. Three in quick succession tilt.
    /// </summary>
    private void Nudge(int dir)
    {
        if (Tilted) return;
        foreach (var b in Balls.Where(b => !b.Frozen && b.Rail == null))
        {
            if (dir == 0)
            {
                b.Vy -= 260;
                b.Vx += (float)(random.NextDouble() - 0.5) * 120;
            }
            else
            {
                b.Vy -= 160;
                b.Vx += dir * NudgeShove + (float)(random.NextDouble() - 0.5) * 80;
            }
        }
        Sfx.Play(Sfx.Thud, 0.6f);
        NudgeFx(dir);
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

    internal const float NudgeShove = 420;

    private void Drain(PinBall b)
    {
        Balls.Remove(b);
        if (b == saucerBall) saucerBall = null;
        if (b == vaultBall) vaultBall = null;
        if (b == magnetBall) magnetBall = null;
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
        if (stormbreak && Balls.Count + autoLaunch <= 1)
        {
            EndStormbreak();
            return;
        }
        if (Balls.Count > 0 || autoLaunch > 0) return;
        if (Tempest) EndTempest();
        if (stormbreak) EndStormbreak();
        if (Eye) EndEye();
        // The bonus counts what this ball did, times the lanes' multiplier.
        var bonus = Tilted ? 0 : (2000 * rampsThisBall + 750 * loopsThisBall + 500 * runesThisBall + 20 * bumpsThisBall + 2000 * wardsThisBall) * Multiplier;
        Score(bonus);
        bonusTotal = bonus;
        Show(Tilted ? "TILT" : "BONUS 0", Gold, 200);
        Begin(Phase.Drained);
    }

    private int bonusTotal;

    /// <summary>The end-of-ball bonus counts up with a tick, the classic count, then holds.</summary>
    private void CountBonus()
    {
        if (bonusTotal <= 0 || Tilted) return;
        var shown = Math.Min(bonusTotal, (int)((long)bonusTotal * phaseTick / 75 / 100 * 100));
        if (phaseTick >= 75) shown = bonusTotal;
        if (phaseTick <= 75 && phaseTick % 5 == 0) Sfx.Play(Sfx.Tick, 0.6f, 1 + phaseTick / 150f);
        bannerText = $"BONUS {shown}";
        bannerTicks = Math.Max(bannerTicks, 30);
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
        rampsThisBall = runesThisBall = bumpsThisBall = wardsThisBall = loopsThisBall = bonusTotal = 0;
        selecting = -1;
        Array.Clear(modeLit);
        superLit = false;
        ResetSkill();
        ResetTable();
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
