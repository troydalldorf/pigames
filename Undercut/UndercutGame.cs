using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Scores;
using Core.Sounds;
using Undercut.Bits;

namespace Undercut;

public enum UndercutMode
{
    /// <summary>One player against five rivals.</summary>
    Solo,
    /// <summary>Two players on split screen, against each other and four rivals.</summary>
    Versus,
    /// <summary>
    /// One car, two people: player 1 drives; player 2, at the far end, is the crew chief. The chief
    /// calls the stop (Yellow), sets fuel save (Blue) and picks the next tires (stick); in the box the
    /// chief works the front wheel guns and the driver the rear ones.
    /// </summary>
    Coop,
}

public enum RacePhase { Select, Grid, Race, Over }

/// <summary>
/// Undercut: an original pit-stop racer. Four laps on a chase-view circuit against computer rivals.
/// Tires wear and the tank holds about 2.7 laps, so every race needs a stop. Call it with Yellow,
/// and the car takes the pit lane at the end of the lap. In the box the four buttons work the four
/// wheel guns (see <see cref="PitCrew"/>), the stick picks the next tires and pushing up releases the car.
///
/// Controls: stick up throttle, down brake, left/right steer. Green boost (battery recharges under
/// braking), Blue fuel save, Red brake, Yellow box. Some circuits get rain, which makes slicks slide.
///
/// Two players race on split screen; player 2's half is turned round to face the far seat. In co-op
/// player 2 is the crew chief, with a strip of race information at their end.
/// Runs in fixed 30-per-second steps timed by a clock.
/// </summary>
public class UndercutGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed, IHoldYellowToPause
{
    /// <summary>Yellow counts as it goes down: the pit wheels are a race against the clock.</summary>
    public bool YellowActsOnPress => true;

    public const int StepsPerSecond = 30;
    public const int Laps = 4;
    private const float Dt = 1f / StepsPerSecond;
    /// <summary>How hard a bend pushes a car outward, per unit of curve and speed squared.</summary>
    public const float Drift = .03f;
    private const double StepMs = 1000.0 / StepsPerSecond;
    private const int LightsSteps = 93;          // Five lights on, then out.
    private const int SoloOverWait = 45;
    private const int VersusOverWait = 120;
    private const int StragglerSteps = 30 * StepsPerSecond;
    private static readonly int[] PositionPoints = { 5000, 3500, 2500, 1600, 900, 400 };

    private static readonly Color[] PlayerColors = { Color.FromArgb(255, 42, 58), Color.FromArgb(34, 211, 238) };
    private static readonly Color[] RivalColors =
    {
        Color.FromArgb(47, 123, 255), Color.FromArgb(38, 194, 129), Color.FromArgb(255, 138, 31),
        Color.FromArgb(155, 92, 255), Color.FromArgb(34, 211, 238),
    };
    private static readonly Color Amber = Color.FromArgb(255, 159, 28);
    private static readonly Color SaveGreen = Color.FromArgb(123, 211, 137);
    private static readonly Color BatteryOn = Color.FromArgb(61, 139, 255);
    private static readonly Color BatteryOff = Color.FromArgb(28, 35, 64);

    private readonly UndercutMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly bool? forceRain;
    private readonly Projection full = new(56), half = new(26), coop = new(48);
    private readonly Racer chief = new(1, Color.White, 0, 0); // Co-op: the crew chief's controller.
    private Racer[] racers = Array.Empty<Racer>();
    private readonly List<Rival> rivals = new();
    private readonly Particles[] smoke = { new(gravity: 0), new(gravity: 0) };
    private readonly Particles[] sparks = { new(gravity: .06f), new(gravity: .06f) };
    private readonly Buttons[] lastButtons = new Buttons[2];
    private readonly JoystickDirection[] lastStick = new JoystickDirection[2];

    private int circuitIndex;
    private int step, gridSteps, overSteps;
    private int rainLap = -1, firstFinishAt = -1, rivalsDoneAt = -1;
    private double lastMs = double.NaN, accumulatedMs;

    /// <param name="circuit">Tests and tools skip the circuit picker by naming one.</param>
    /// <param name="rain">Tests force rain on or off; otherwise the circuit's chance decides.</param>
    public UndercutGame(UndercutMode mode = UndercutMode.Solo, Func<double>? clockMs = null, Random? random = null,
        int? circuit = null, bool? rain = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        forceRain = rain;
        circuitIndex = circuit ?? 0;
        Setup();
        if (circuit != null) Phase = RacePhase.Grid;
    }

    private bool TwoPlayer => mode == UndercutMode.Versus;
    private bool Coop => mode == UndercutMode.Coop;
    private Projection View => TwoPlayer ? half : Coop ? coop : full;
    /// <summary>Every controller in play: the racers', plus the crew chief's in co-op.</summary>
    private IEnumerable<Racer> Controllers => Coop ? racers.Append(chief) : racers;
    /// <summary>Whose Yellow and Blue run the strategy for this car.</summary>
    private Buttons StrategyPresses(Racer r) => Coop ? chief.Pressed : r.Pressed;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => Coop ? $"undercut-coop-{Circuit.Key}" : $"undercut-{Circuit.Key}";
    public string HighScoreTitle => Circuit.Name;
    public int FinalScore { get; private set; }

    // Read-only views, for tests and tools.
    public RacePhase Phase { get; private set; } = RacePhase.Select;
    public Circuit Circuit => Circuit.All[circuitIndex];
    public IReadOnlyList<Racer> Racers => racers;
    public IReadOnlyList<Rival> Rivals => rivals;
    public float Wetness { get; private set; }
    public bool Raining => rainLap > 0;
    public float RaceTime { get; private set; }
    public int Steps => step;

    private void Setup()
    {
        rivals.Clear();
        if (TwoPlayer)
        {
            racers = new[] { new Racer(0, PlayerColors[0], 5, -.45f), new Racer(1, PlayerColors[1], 5, .45f) };
            rivals.Add(new Rival(RivalColors[0], 40, -.45f, 40.4f, 2));
            rivals.Add(new Rival(RivalColors[1], 30, .45f, 40.0f, 3));
            rivals.Add(new Rival(RivalColors[2], -10, -.45f, 39.2f, 1));
            rivals.Add(new Rival(RivalColors[3], -20, .45f, 38.8f, 3));
        }
        else
        {
            racers = new[] { new Racer(0, PlayerColors[0], 0, .45f) };
            rivals.Add(new Rival(RivalColors[0], 40, -.45f, 40.4f, 2));
            rivals.Add(new Rival(RivalColors[1], 30, .45f, 40.0f, 3));
            rivals.Add(new Rival(RivalColors[2], 20, -.45f, 39.6f, 2));
            rivals.Add(new Rival(RivalColors[3], -10, -.45f, 39.2f, 1));
            rivals.Add(new Rival(RivalColors[4], -20, .45f, 38.8f, 3));
        }
        var rain = forceRain ?? random.NextDouble() < Circuit.RainChance;
        rainLap = -1;
        Wetness = 0;
        RainLap = rain ? 2 + random.Next(2) : -1;
        RaceTime = 0;
        gridSteps = 0;
    }

    /// <summary>The lap (1-based) on which rain arrives, or -1 for a dry race.</summary>
    public int RainLap { get; private set; }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => ReadInput(0, console);

    // Player 2's half of the screen is turned round to face them, so their stick needs no turning.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (TwoPlayer || Coop) ReadInput(1, console);
    }

    private void ReadInput(int i, IPlayerConsole console)
    {
        var r = i < racers.Length ? racers[i] : chief;
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        r.Pressed |= buttons & ~lastButtons[i];
        r.Pushed |= stick & ~lastStick[i];
        lastButtons[i] = buttons;
        lastStick[i] = stick;
        r.Up = stick.IsUp();
        r.Down = stick.IsDown();
        r.Left = stick.IsLeft();
        r.Right = stick.IsRight();
        r.Green = buttons.IsGreenPushed();
        r.Blue = buttons.IsBluePushed();
        r.Red = buttons.IsRedPushed();
        r.Yellow = buttons.IsYellowPushed();

        // Lights are written only when they change (each write is a slow I2C transfer), or every half second.
        var lights = Lights(r);
        if (lights == r.LightsShown && step - r.LightsWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: lights.B, yellow: lights.Y);
        r.LightsShown = lights;
        r.LightsWrittenAt = step;
    }

    private (bool R, bool G, bool B, bool Y) Lights(Racer r)
    {
        if (Phase == RacePhase.Select) return (false, true, false, false);
        if (Coop) return CoopLights(r);
        if (Phase == RacePhase.Over || r.Finished) return (false, !TwoPlayer && overSteps >= SoloOverWait, false, false);
        if (Phase == RacePhase.Grid) return (false, false, false, false);
        if (r.Crew != null)
        {
            if (r.Crew.Ready) return (true, true, true, true);
            bool Lit(int i) => r.Crew.Wheels[i].Stage == 0 || r.Crew.Wheels[i].InWindow;
            return (Lit(2), Lit(0), Lit(1), Lit(3));
        }
        var yellow = r.Box ? step % 16 < 8 : !r.PitLane && NeedsStop(r);
        return (true, r.Battery > .15f, r.Save, yellow);
    }

    // Co-op: the driver has throttle, boost, brake and the rear guns; the chief has strategy and the front guns.
    private (bool R, bool G, bool B, bool Y) CoopLights(Racer who)
    {
        var car = racers[0];
        var isChief = who == chief;
        if (Phase == RacePhase.Over || car.Finished) return (false, overSteps >= SoloOverWait, false, false);
        if (Phase == RacePhase.Grid) return (false, false, false, false);
        if (car.Crew != null)
        {
            bool Lit(int i) => car.Crew.Ready || car.Crew.Wheels[i].Stage == 0 || car.Crew.Wheels[i].InWindow;
            return isChief ? (false, Lit(0), Lit(1), false) : (Lit(2), false, false, Lit(3));
        }
        if (!isChief) return (true, car.Battery > .15f, false, false);
        var yellow = car.Box ? step % 16 < 8 : !car.PitLane && NeedsStop(car);
        return (false, false, car.Save, yellow);
    }

    private bool NeedsStop(Racer r) => r.Stops == 0 && (r.Range < Remaining(r) || r.Wear > .6f) || r.Wear > .8f;

    private float Remaining(Racer r) => Math.Max(0, Laps * Circuit.Length - r.D);

    // ---------- Steps ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - StepMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var steps = (int)Math.Round(accumulatedMs / StepMs);
        accumulatedMs -= steps * StepMs;
        for (var i = 0; i < Math.Min(steps, 3); i++) Step();
    }

    private void Step()
    {
        step++;
        foreach (var r in racers)
            if (r.MessageSteps > 0) r.MessageSteps--;

        switch (Phase)
        {
            case RacePhase.Select:
                foreach (var r in Controllers)
                {
                    var turn = (r.Pushed.IsRight() ? 1 : 0) - (r.Pushed.IsLeft() ? 1 : 0);
                    if (turn != 0)
                    {
                        circuitIndex = (circuitIndex + turn + Circuit.All.Length) % Circuit.All.Length;
                        Sfx.Play(Sfx.Tick);
                        Setup();
                    }
                }
                if (Controllers.Any(r => (r.Pressed & Buttons.Green) != 0))
                {
                    Setup();
                    Sfx.Play(Sfx.Select);
                    Phase = RacePhase.Grid;
                }
                break;
            case RacePhase.Grid:
                if (++gridSteps % 15 == 0 && gridSteps <= 75) Sfx.Play(Sfx.Beat);
                if (gridSteps >= LightsSteps)
                {
                    Phase = RacePhase.Race;
                    Sfx.Play(Sfx.Go);
                    foreach (var r in racers) r.Say("GO GO GO", 40);
                }
                break;
            case RacePhase.Race:
            case RacePhase.Over:
                RaceStep();
                break;
        }

        for (var i = 0; i < 2; i++)
        {
            smoke[i].Update();
            sparks[i].Update();
        }
        foreach (var r in Controllers)
        {
            r.Pressed = Buttons.None;
            r.Pushed = JoystickDirection.None;
        }
    }

    private void RaceStep()
    {
        RaceTime += Dt;
        UpdateRain();
        if (Coop && racers[0].Crew == null)
        {
            var turn = (chief.Pushed.IsRight() ? 1 : 0) - (chief.Pushed.IsLeft() ? 1 : 0);
            if (turn != 0)
            {
                var car = racers[0];
                car.Planned = (Compound)(((int)(car.Planned ?? car.Tires) + turn + 4) % 4);
                car.Say($"NEXT {Tires.Names[(int)car.Planned]}", 45);
                Sfx.Play(Sfx.Tick);
            }
        }
        foreach (var r in racers)
        {
            if (r.SfxCool > 0) r.SfxCool--;
            r.Bumped = false;
            if (r.Crew != null) Service(r);
            else Drive(r);
        }
        UpdateRivals();
        Collide();
        foreach (var r in racers) CountLaps(r);
        foreach (var r in racers) Overtake(r);
        CheckEnd();
    }

    private void UpdateRain()
    {
        if (RainLap < 0) return;
        var leaderLap = Math.Max(racers.Max(r => r.Lap), (int)Math.Floor(rivals.Max(v => v.D) / Circuit.Length)) + 1;
        if (rainLap < 0 && leaderLap >= RainLap)
        {
            rainLap = RainLap;
            foreach (var r in racers) r.Say("RAIN! WETS?", 90);
            Sfx.Play(Sfx.Warning, 0.7f);
        }
        if (rainLap > 0) Wetness = Math.Min(1, Wetness + .06f * Dt);
    }

    private void Drive(Racer r)
    {
        var c = Circuit;
        if (r.Finished)
        {
            // Cool-down: coast to a stop near the middle of the road.
            r.V = Math.Max(0, r.V - 6 * Dt);
            r.X += (0 - r.X) * Math.Min(1, Dt);
            r.D += r.V * Dt;
            r.Braking = r.Boosting = r.Sliding = false;
            return;
        }

        var curve = c.CurveAt(r.D);
        var pos = c.Mod(r.D);
        var throttle = r.Up;
        var brake = r.Down || r.Red;
        r.Braking = brake;

        if ((StrategyPresses(r) & Buttons.Yellow) != 0 && !r.PitLane)
        {
            r.Box = !r.Box;
            r.Say(r.Box ? "BOX BOX" : "STAY OUT", 45);
            Sfx.Play(Sfx.Click);
        }
        if ((StrategyPresses(r) & Buttons.Blue) != 0)
        {
            r.Save = !r.Save;
            r.Say(r.Save ? "FUEL SAVE ON" : "FULL POWER", 45);
            Sfx.Play(r.Save ? Sfx.PowerDown : Sfx.PowerUp, 0.7f);
        }
        if (r.Box && !r.PitLane && pos >= c.PitIn && pos < c.PitIn + 25)
        {
            r.PitLane = true;
            r.Box = false;
            r.Serviced = false;
            r.ExitAt = (MathF.Floor(r.D / c.Length) + 1) * c.Length + Circuit.PitOut;
            r.Say("PIT LANE", 45);
            Sfx.Play(Sfx.Whoosh, 0.7f);
        }

        var grip = r.Wear >= 1 ? .3f : Tires.Grip(r.Tires, Wetness) * (1 - .6f * MathF.Pow(r.Wear, 1.5f));
        var maxV = Racer.TopSpeed * (r.Save ? .9f : 1);
        if (r.Wear >= 1) maxV = 24;
        if (r.Fuel <= 0) maxV = 8;
        var wasBoosting = r.Boosting;
        r.Boosting = r.Green && throttle && r.Battery > 0 && !r.PitLane;
        if (r.Boosting && !wasBoosting) Sfx.Play(Sfx.Dash, 0.8f);
        if (r.Boosting)
        {
            maxV += Racer.BoostSpeed;
            r.Battery = Math.Max(0, r.Battery - .4f * Dt);
        }
        r.Battery = Math.Min(1, r.Battery + (brake ? .3f : .02f) * Dt);
        var wasOffRoad = r.OffRoad;
        r.OffRoad = Math.Abs(r.X) > 1.06f && !r.PitLane;
        if (r.OffRoad && !wasOffRoad && r.V > 8) Sfx.Play(Sfx.Scrape, 1.5f);
        if (r.OffRoad) maxV = Math.Min(maxV, 16);
        if (r.PitLane)
        {
            maxV = Math.Min(maxV, Racer.Limiter);
            var target = r.Serviced && r.D > r.ExitAt - 28 ? .7f : 1.45f;
            r.X += (target - r.X) * Math.Min(1, 3 * Dt);
            throttle = !brake;
        }

        if (throttle)
            r.V = r.V < maxV ? Math.Min(maxV, r.V + (r.Boosting ? 20 : 13) * Dt) : Math.Max(maxV, r.V - 25 * Dt);
        else r.V = Math.Max(0, r.V - (brake ? 30 : 5) * Dt);
        if (r.V > maxV) r.V = Math.Max(maxV, r.V - 25 * Dt);

        var wasSliding = r.Sliding;
        r.Sliding = false;
        if (!r.PitLane)
        {
            var steer = (r.Right ? 1 : 0) - (r.Left ? 1 : 0);
            r.X += steer * 1.5f * grip * Math.Min(1, r.V / 10) * Dt;
            var drift = curve * r.V * r.V * Drift;
            r.X -= drift * Dt;
            r.Sliding = Math.Abs(drift) > 1.2f * grip && r.V > 15;
            if (r.Sliding && !wasSliding) Sfx.Play(Sfx.Skid, 0.7f);
            r.X = Math.Clamp(r.X, -2, 2);
        }

        var distance = r.V * Dt;
        r.Wear = Math.Min(1, r.Wear + distance * Tires.WearRate(r.Tires, Wetness) * (1 + 25 * Math.Abs(curve)) * (r.OffRoad ? 2 : 1)
                             + (r.Sliding ? .0015f : 0));
        r.Fuel = Math.Max(0, r.Fuel - distance * (r.Save ? .6f : 1) / Racer.TankUnits);

        if (r.PitLane && !r.Serviced && pos >= c.Box && pos < c.Box + 10)
        {
            r.Crew = new PitCrew(r.Planned ?? r.Tires, random);
            r.V = 0;
            r.Say("BOX", 30);
            Sfx.Play(Sfx.Thud, 0.7f);
            return;
        }
        if (r.PitLane && r.Serviced && r.D >= r.ExitAt)
        {
            r.PitLane = false;
            r.Say("GO GO GO", 30);
            Sfx.Play(Sfx.Dash, 0.8f);
        }

        r.D += distance;
        r.Background += curve * r.V * Dt * 1.6f;
        Effects(r);

        if (r.Wear >= .75f && r.Warned < 1)
        {
            r.Warned = 1;
            r.Say("TIRES GOING", 75);
            Sfx.Play(Sfx.Alarm, 0.7f);
        }
        if (r.Wear >= 1 && r.Warned < 2)
        {
            r.Warned = 2;
            r.Say("TIRES GONE BOX", 90);
            Sfx.Play(Sfx.Warning, 0.7f);
        }
    }

    private void Effects(Racer r)
    {
        var p = View;
        var spread = 5 * p.CarScale;
        float Side() => random.Next(2) == 0 ? -spread : spread;
        float Jitter(float a) => ((float)random.NextDouble() - .5f) * a;
        if (r.Sliding || (r.Wear >= 1 && r.V > 8))
            smoke[r.Id].Add(32 + Side(), p.CarY - 1, Jitter(.5f), .15f + (float)random.NextDouble() * .25f, Color.FromArgb(200, 200, 200), 14);
        if (r.OffRoad && r.V > 5)
            smoke[r.Id].Add(32 + Side(), p.CarY - 1, Jitter(.8f), .3f, Circuit.Night ? Color.FromArgb(90, 90, 110) : Color.FromArgb(150, 125, 70), 10);
        if (Wetness > .3f && r.V > 15 && step % 2 == 0)
            smoke[r.Id].Add(32 + Side(), p.CarY - 1, Jitter(.6f), .3f + (float)random.NextDouble() * .3f, Color.FromArgb(150, 180, 230), 10);
    }

    private void Service(Racer r)
    {
        var crew = r.Crew!;
        // In co-op the chief works the front guns (Green, Blue) and the driver the rear (Red, Yellow).
        var guns = Coop ? (chief.Pressed & (Buttons.Green | Buttons.Blue)) | (r.Pressed & (Buttons.Red | Buttons.Yellow)) : r.Pressed;
        int Progress() => crew.Wheels.Sum(w => w.Stage);
        int Done() => crew.Wheels.Count(w => w.Stage == 3);
        var (stages, done) = (Progress(), Done());
        if (crew.Step(Dt, guns))
        {
            r.Say("CROSS THREAD", 25);
            Sfx.Play(Sfx.Error);
        }
        else if (Done() > done) Sfx.Play(Sfx.Place, pitch: 1 + Done() * 0.1f);
        else if (Progress() > stages) Sfx.Play(Sfx.Click);
        r.Fuel = Math.Min(1, r.Fuel + PitCrew.FuelRate * Dt);
        var pushed = Coop ? r.Pushed | chief.Pushed : r.Pushed;
        if (pushed.IsLeft()) crew.Pick = (Compound)(((int)crew.Pick + 3) % 4);
        if (pushed.IsRight()) crew.Pick = (Compound)(((int)crew.Pick + 1) % 4);
        if (!r.Pushed.IsUp()) return;
        if (!crew.Ready)
        {
            r.Say("WHEELS NOT ON", 40);
            Sfx.Play(Sfx.Error);
            return;
        }
        r.Tires = crew.Pick;
        r.Planned = null;
        r.Wear = 0;
        r.Warned = 0;
        r.Serviced = true;
        r.Stops++;
        r.Crew = null;
        r.Say($"{crew.Time:0.0}S STOP", 60);
        Sfx.Play(Sfx.PowerUp);
    }

    private void UpdateRivals()
    {
        var c = Circuit;
        foreach (var v in rivals)
        {
            var pos = c.Mod(v.D);
            var lap = (int)MathF.Floor(v.D / c.Length) + 1;
            if (v.StopLeft > 0)
            {
                v.StopLeft -= Dt;
                if (v.StopLeft <= 0)
                {
                    v.Wear = 0;
                    v.OnWets = v.WantsWets;
                }
                continue;
            }
            var target = v.Lane;
            float speed;
            if (v.Pitting)
            {
                target = 1.45f;
                speed = Racer.Limiter;
                if (!v.Stopped && pos >= c.Box && pos < c.Box + 10)
                {
                    v.Stopped = true;
                    v.StopLeft = 3.2f + (float)random.NextDouble() * 1.4f;
                    v.ExitAt = (MathF.Floor(v.D / c.Length) + 1) * c.Length + Circuit.PitOut;
                    continue;
                }
                if (v.Stopped && v.D > v.ExitAt - 28) target = v.Lane;
                if (v.Stopped && v.D >= v.ExitAt) v.Pitting = false;
            }
            else
            {
                var planned = !v.Pitted && lap == v.PitLap;
                var forRain = Wetness > .5f && !v.OnWets && lap < Laps;
                if ((planned || forRain) && pos >= c.PitIn - 40 && pos < c.PitIn)
                {
                    v.Pitting = true;
                    v.Pitted = true;
                    v.Stopped = false;
                    v.WantsWets = Wetness > .3f;
                }
                var weather = v.OnWets ? 1 - .1f * (1 - Wetness) : 1 - .22f * Wetness;
                // Rivals corner by the same rule as the player's car: no faster than their grip allows.
                var grip = Tires.Grip(v.OnWets ? Compound.Wet : Compound.Medium, Wetness) * (1 - .25f * v.Wear);
                var bend = Math.Max(Math.Abs(c.CurveAt(v.D)), 1e-5f);
                var cornering = MathF.Sqrt(1.5f * grip * .92f / (bend * Drift));
                speed = Math.Min(v.Pace * c.RivalPace * (1 - .06f * v.Wear) * weather, cornering);
                if (lap > Laps) speed *= .6f; // Cool-down lap.
            }

            // Don't drive through a player: sit behind them and look for a way round.
            foreach (var r in racers)
            {
                if (r.Crew != null) continue;
                var gap = RoadView.Gap(v.D, r.D, c.Length);
                if (gap > 0 && gap < 1.6f && Math.Abs(v.X - r.X) < .5f && !v.Pitting)
                {
                    speed = Math.Min(speed, r.V);
                    v.Lane = v.X > r.X ? Math.Min(.7f, v.Lane + .02f) : Math.Max(-.7f, v.Lane - .02f);
                }
            }
            v.X += (target - v.X) * Math.Min(1, 2 * Dt);
            v.Wear = Math.Min(1, v.Wear + speed * Dt / 2700);
            v.V = speed;
            v.D += speed * Dt;
            if (v.FinishTime < 0 && v.D >= Laps * c.Length) v.FinishTime = RaceTime;
        }
    }

    private void Collide()
    {
        var c = Circuit;
        foreach (var r in racers)
        {
            if (r.Crew != null || r.Finished) continue;
            var others = rivals.Where(v => !v.InBox).Select(v => (v.D, v.X, v.V))
                .Concat(racers.Where(o => o != r && o.Crew == null).Select(o => (o.D, o.X, o.V)));
            foreach (var (od, ox, ov) in others)
            {
                var gap = RoadView.Gap(r.D, od, c.Length);
                if (gap <= 0 || gap >= 1.3f || Math.Abs(ox - r.X) >= .46f) continue;
                r.V = Math.Min(r.V, ov * .85f);
                r.D -= 1.3f - gap;
                r.X += (r.X >= ox ? 1 : -1) * .08f;
                r.Wear = Math.Min(1, r.Wear + .01f);
                if (!r.Bumped)
                {
                    var p = View;
                    for (var i = 0; i < 6; i++)
                        sparks[r.Id].Add(32 + ((float)random.NextDouble() - .5f) * 8 * p.CarScale, p.CarY - 7 * p.CarScale,
                            ((float)random.NextDouble() - .5f) * 1.2f, -(float)random.NextDouble() * .8f,
                            i % 2 == 0 ? RoadView.Gold : Color.FromArgb(255, 120, 40), 10);
                }
                if (!r.Bumped && r.SfxCool == 0)
                {
                    r.SfxCool = 8;
                    Sfx.PlayVaried(Sfx.Clang, 0.5f);
                }
                r.Bumped = true;
            }
        }
    }

    private int Rank(Racer r)
    {
        if (r.Finished) return r.FinishPos;
        return 1 + rivals.Count(v => v.D > r.D) + racers.Count(o => o != r && (o.Finished || o.D > r.D));
    }

    /// <summary>A chime when a player's car gains a place on the road.</summary>
    private void Overtake(Racer r)
    {
        if (r.Finished || r.Crew != null || RaceTime < 3) return;
        var rank = Rank(r);
        if (r.LastRank > 0 && rank < r.LastRank) Sfx.Play(Sfx.Combo, 0.7f);
        r.LastRank = rank;
    }

    private void CountLaps(Racer r)
    {
        if (r.Finished) return;
        var lap = (int)MathF.Floor(r.D / Circuit.Length);
        if (lap <= r.Lap) return;
        r.Lap = lap;
        if (lap >= Laps)
        {
            r.FinishPos = Rank(r);
            r.Finished = true;
            r.FinishTime = RaceTime;
            r.Say("FINISH", 60);
            Sfx.Play(r.FinishPos <= 3 ? Sfx.LevelUp : Sfx.Clear);
            return;
        }
        if (r.Range < Remaining(r) && !r.Box && r.Stops == 0) r.Say("LOW FUEL BOX", 90);
        else r.Say(lap == Laps - 1 ? "FINAL LAP" : $"LAP {lap + 1}/{Laps}", 60);
        Sfx.Play(lap == Laps - 1 ? Sfx.Alarm : Sfx.Coin, 0.8f);
    }

    private void CheckEnd()
    {
        if (Phase == RacePhase.Over)
        {
            overSteps++;
            if (TwoPlayer)
            {
                if (overSteps >= VersusOverWait && State == GameOverState.None)
                    State = racers[0].FinishPos < racers[1].FinishPos ? GameOverState.Player1Wins : GameOverState.Player2Wins;
            }
            else if (overSteps >= SoloOverWait && Controllers.Any(c => (c.Pressed & Buttons.Green) != 0) && State == GameOverState.None)
                State = GameOverState.ScoreComplete;
            return;
        }

        // Stragglers: once the rivals are all home (solo) or the other player has finished (versus),
        // the last car still running gets thirty seconds before it's classified where it is.
        if (rivalsDoneAt < 0 && rivals.All(v => v.D >= Laps * Circuit.Length)) rivalsDoneAt = step;
        if (firstFinishAt < 0 && racers.Any(r => r.Finished)) firstFinishAt = step;
        var deadline = TwoPlayer ? firstFinishAt : rivalsDoneAt;
        if (deadline >= 0 && step - deadline > StragglerSteps)
            foreach (var r in racers.Where(r => !r.Finished))
            {
                r.FinishPos = Rank(r);
                r.Finished = true;
                r.FinishTime = -1;
                r.Say("OUT OF TIME", 90);
            }

        if (racers.All(r => r.Finished))
        {
            Phase = RacePhase.Over;
            overSteps = 0;
            var me = racers[0];
            FinalScore = TwoPlayer ? 0
                : me.FinishTime < 0 ? 100 * me.Lap
                : PositionPoints[Math.Clamp(me.FinishPos, 1, 6) - 1] + Math.Max(0, (int)((300 - me.FinishTime) * 10));
        }
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        if (TwoPlayer)
        {
            DrawPlayer(new Viewport(display, 32, 32), racers[0], half);
            DrawPlayer(new Viewport(new RotatedDisplay(display), 32, 32), racers[1], half);
        }
        else if (Coop)
        {
            DrawPlayer(new Viewport(display, 8, 56), racers[0], coop);
            DrawChief(new Viewport(new RotatedDisplay(display), 56, 8));
        }
        else DrawPlayer(new Viewport(display, 0, 64), racers[0], full);
    }

    private static string Time(float seconds) =>
        seconds < 0 ? "DNF" : $"{(int)seconds / 60}:{seconds % 60:00.0}";

    private void DrawPlayer(IDisplay d, Racer r, Projection p)
    {
        var big = d.Height >= 56;
        if (r.Crew != null)
        {
            var needed = Math.Min(1, Remaining(r) / Racer.TankUnits + .02f);
            if (big)
            {
                var tall = d.Height >= 64;
                var crewTop = tall ? 16 : 8;
                d.DrawRectangle(0, 0, 64, d.Height, RoadView.Dash, RoadView.Dash);
                if (tall)
                {
                    TinyFont.DrawCentered(d, 32, 3, RoadView.Gold, "PIT STOP");
                    if (r.MessageSteps > 0) TinyFont.DrawCentered(d, 32, 9, RoadView.White, r.Message);
                    else TinyFont.DrawCentered(d, 32, 9, RoadView.Grey, $"P{Rank(r)} LAP {Math.Min(Laps, r.Lap + 1)}/{Laps}");
                }
                else TinyFont.DrawCentered(d, 32, 1, r.MessageSteps > 0 ? RoadView.White : RoadView.Gold, r.MessageSteps > 0 ? r.Message : "PIT STOP");
                RoadView.DrawCrew(new Viewport(d, crewTop, 32), r, needed, step);
                var hint = crewTop + 35;
                if (r.Crew.Ready)
                {
                    TinyFont.DrawCentered(d, 32, hint, RoadView.Mint, "STICK UP TO GO");
                    TinyFont.DrawCentered(d, 32, hint + 7, RoadView.Grey, "<> CHANGE TIRE");
                }
                else
                {
                    TinyFont.DrawCentered(d, 32, hint, RoadView.White, Coop ? "REAR: RED YELLOW" : "PRESS LIT WHEEL");
                    TinyFont.DrawCentered(d, 32, hint + 7, RoadView.Grey, "AGAIN IN WINDOW");
                }
            }
            else RoadView.DrawCrew(d, r, needed, step);
            return;
        }

        var marks = rivals.Select(v => new CarMark(v.D, v.X, v.Body, false, true))
            .Concat(racers.Where(o => o != r).Select(o => new CarMark(o.D, o.X, o.Body, o.Braking, true)));
        RoadView.Draw(d, p, Circuit, r, marks, Wetness, step, r.Boosting);
        smoke[r.Id].Draw(d);
        sparks[r.Id].Draw(d);

        if (Phase == RacePhase.Select)
        {
            DrawSelect(d, big);
            return;
        }
        DrawHud(d, r, p.ViewHeight);
        if (Phase == RacePhase.Grid) DrawLights(d, big ? 3 : 1);
        if (r.Finished) DrawFinish(d, r, big);
        else DrawMessage(d, r, 1);
    }

    private void DrawSelect(IDisplay d, bool big)
    {
        var name = $"< {Circuit.Name} >";
        if (big)
        {
            d.DrawRectangle(0, 0, 64, 21, RoadView.Dash, RoadView.Dash);
            TinyFont.DrawCentered(d, 32, 2, RoadView.Gold, "UNDERCUT", 2);
            TinyFont.DrawCentered(d, 32, 14, RoadView.White, name);
            d.DrawRectangle(0, d.Height - 14, 64, 14, RoadView.Dash, RoadView.Dash);
            TinyFont.DrawCentered(d, 32, d.Height - 13, RoadView.Mint, "GREEN TO RACE");
            TinyFont.DrawCentered(d, 32, d.Height - 6, RoadView.Grey, Circuit.RainChance > .5f ? "RAIN LIKELY" : $"{Laps} LAPS 1 STOP");
        }
        else
        {
            d.DrawRectangle(0, 0, 64, 7, RoadView.Dash, RoadView.Dash);
            TinyFont.DrawCentered(d, 32, 1, RoadView.White, name);
            d.DrawRectangle(0, 25, 64, 7, RoadView.Dash, RoadView.Dash);
            TinyFont.DrawCentered(d, 32, 26, RoadView.Mint, "GREEN TO RACE");
        }
    }

    private void DrawHud(IDisplay d, Racer r, int top)
    {
        d.DrawRectangle(0, top, 64, d.Height - top, RoadView.Dash, RoadView.Dash);
        var y = top + (d.Height - top >= 8 ? 2 : 1);
        var rank = Rank(r);
        TinyFont.Draw(d, 1, y, rank == 1 ? RoadView.Gold : RoadView.White, $"P{rank}");
        TinyFont.Draw(d, 11, y, RoadView.Grey, $"{Math.Min(Laps, r.Lap + 1)}/{Laps}");
        var tires = (int)MathF.Round((1 - r.Wear) * 12);
        var fuel = (int)MathF.Round(Math.Clamp(r.Fuel, 0, 1) * 12);
        for (var x = 0; x < 12; x++)
        {
            var t = x < tires ? Tires.WearColor(r.Wear) : RoadView.Dim;
            d.DrawLine(25 + x, y, 25 + x, y + 1, t);
            d.DrawLine(25 + x, y + 3, 25 + x, y + 4, x < fuel ? (r.Save ? SaveGreen : Amber) : RoadView.Dim);
        }
        for (var i = 0; i < 5; i++)
            d.DrawLine(39, y + 4 - i, 40, y + 4 - i, r.Battery * 5 > i ? BatteryOn : BatteryOff);
        TinyFont.Draw(d, 43, y, Tires.Colors[(int)r.Tires], Tires.Letters[(int)r.Tires]);
        var kmh = ((int)MathF.Round(r.V * 7.5f)).ToString();
        TinyFont.Draw(d, 64 - TinyFont.Width(kmh), y, RoadView.White, kmh);
    }

    /// <summary>
    /// Co-op: the crew chief's 64 by 8 strip at the far end. Position and the gaps (in seconds) to the
    /// cars ahead and behind, the tires ready for the stop, and whether the stop is called; tire and
    /// fuel bars along the bottom row. In the box it shows which guns are theirs.
    /// </summary>
    private void DrawChief(IDisplay d)
    {
        var car = racers[0];
        d.DrawRectangle(0, 0, 64, 8, RoadView.Dash, RoadView.Dash);
        if (Phase is RacePhase.Select or RacePhase.Grid)
        {
            TinyFont.DrawCentered(d, 32, 1, RoadView.Gold, Phase == RacePhase.Select ? "CREW CHIEF" : "STAND BY");
            return;
        }
        if (car.Finished)
        {
            TinyFont.DrawCentered(d, 32, 1, car.FinishPos == 1 ? RoadView.Gold : RoadView.White, $"P{car.FinishPos} {Time(car.FinishTime)}");
            return;
        }
        if (car.Crew != null)
        {
            TinyFont.Draw(d, 1, 1, RoadView.White, "FRONT");
            d.DrawRectangle(24, 1, 5, 5, RoadView.ButtonColors[0], RoadView.ButtonColors[0]);
            d.DrawRectangle(31, 1, 5, 5, RoadView.ButtonColors[1], RoadView.ButtonColors[1]);
            if (car.Crew.Ready && step % 16 < 10) TinyFont.Draw(d, 44, 1, RoadView.Mint, "GO");
            return;
        }
        var rank = Rank(car);
        TinyFont.Draw(d, 0, 1, rank == 1 ? RoadView.Gold : RoadView.White, $"P{rank}");
        float? ahead = null, behind = null;
        foreach (var v in rivals)
        {
            if (v.D > car.D) ahead = Math.Min(ahead ?? float.MaxValue, v.D - car.D);
            else behind = Math.Min(behind ?? float.MaxValue, car.D - v.D);
        }
        static string Gap(float? units, char sign) => units == null ? "--" : $"{sign}{Math.Min(9.9f, units.Value / 36):0.0}";
        TinyFont.Draw(d, 9, 1, Color.FromArgb(255, 120, 110), Gap(ahead, '-'));
        TinyFont.Draw(d, 26, 1, Color.FromArgb(130, 220, 150), Gap(behind, '+'));
        var next = car.Planned ?? car.Tires;
        d.DrawRectangle(43, 2, 3, 3, Tires.Colors[(int)next], Tires.Colors[(int)next]);
        if (car.Box && step % 16 < 10) TinyFont.Draw(d, 49, 1, RoadView.Yellow, "BOX");
        else if (car.Save) TinyFont.Draw(d, 49, 1, Color.FromArgb(123, 211, 137), "ECO");
        var tires = (int)MathF.Round((1 - car.Wear) * 31);
        var fuel = (int)MathF.Round(Math.Clamp(car.Fuel, 0, 1) * 31);
        if (tires > 0) d.DrawLine(0, 7, tires - 1, 7, Tires.WearColor(car.Wear));
        if (fuel > 0) d.DrawLine(33, 7, 32 + fuel, 7, Amber);
    }

    private void DrawLights(IDisplay d, int y)
    {
        d.DrawRectangle(16, y, 32, 5, RoadView.Ink, RoadView.Ink);
        var lit = Math.Min(5, gridSteps / 15);
        for (var i = 0; i < 5; i++)
            d.DrawRectangle(18 + 6 * i, y + 1, 3, 3, i < lit ? RoadView.Scarlet : Color.FromArgb(58, 16, 16),
                i < lit ? RoadView.Scarlet : Color.FromArgb(58, 16, 16));
    }

    private void DrawMessage(IDisplay d, Racer r, int y)
    {
        string? text = null;
        var color = RoadView.White;
        if (r.MessageSteps > 0) text = r.Message;
        else if (r.Box && step % 16 < 10)
        {
            text = "BOX";
            color = RoadView.Yellow;
        }
        else if (r.PitLane && r.Crew == null) text = "PIT";
        if (text == null) return;
        var w = TinyFont.Width(text);
        d.DrawRectangle(31 - w / 2 - 1, y - 1, w + 3, 7, RoadView.Dash, RoadView.Dash);
        TinyFont.DrawCentered(d, 32, y, color, text);
    }

    private void DrawFinish(IDisplay d, Racer r, bool big)
    {
        var title = "FINISH";
        if (TwoPlayer && Phase == RacePhase.Over)
            title = r.FinishPos < racers.First(o => o != r).FinishPos ? "WINNER" : "BEATEN";
        var gold = r.FinishPos == 1 ? RoadView.Gold : RoadView.White;
        if (big)
        {
            d.DrawRectangle(8, 12, 48, 34, RoadView.Dash, RoadView.Dash);
            TinyFont.DrawCentered(d, 32, 14, RoadView.White, title);
            TinyFont.DrawCentered(d, 32, 22, gold, $"P{r.FinishPos}", 3);
            TinyFont.DrawCentered(d, 32, 39, RoadView.Grey, Time(r.FinishTime));
            if (Phase == RacePhase.Over && overSteps >= SoloOverWait && step % 30 < 20)
                TinyFont.DrawCentered(d, 32, d.Height - 6, RoadView.Mint, "GREEN");
        }
        else
        {
            d.DrawRectangle(10, 1, 44, 24, RoadView.Dash, RoadView.Dash);
            TinyFont.DrawCentered(d, 32, 2, RoadView.White, title);
            TinyFont.DrawCentered(d, 32, 9, gold, $"P{r.FinishPos}", 2);
            TinyFont.DrawCentered(d, 32, 19, RoadView.Grey, Time(r.FinishTime));
        }
    }
}
