using System.Diagnostics;
using Breakaway.Bits;
using Core;
using Core.Scores;
using Core.Sounds;

namespace Breakaway;

public enum BreakawayMode
{
    /// <summary>One player against five computer cars.</summary>
    Solo,
    /// <summary>Two players on a split panel, player 2's half turned to face them, plus four computer cars.</summary>
    Versus,
}

public enum BreakawayPhase { Title, Racing, Results }

/// <summary>
/// Breakaway: an original pseudo-3D sky-highway racer. Three laps over a highway that falls away
/// under you: breakaway lanes, a bridge-out jump, a toppling tower, a run that builds itself out of the
/// abyss, a crane, a maglev, a corkscrew. Drift for boost, nitro, one power-up each (shield, homing
/// rocket, shock ring, hover), and takedowns by ramming. Three tracks: Neon Strait, Stormline and
/// Island Run.
///
/// Stick steers, down brakes, Red drifts, Green fires nitro (and starts the race), Blue uses the
/// power-up. Yellow is left alone: player one's pauses every game.
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public partial class BreakawayGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int AfterRaceTicks = 150, ResultsMinTicks = 60, ResultsMaxTicks = 60 * 12;
    private const double SlowFactor = 0.35;

    private readonly BreakawayMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { new(0), new(1) };
    private readonly MusicLoop music = new();
    private double lastMs = double.NaN, accumulatedMs, slowAcc;
    private int tick, phaseTicks, track;
    private Race? preview;
    private List<Car> results = new();
    private int finalScore;
    private readonly int[] scrapeAt = { -99, -99 };

    public BreakawayGame() : this(BreakawayMode.Solo) { }

    public BreakawayGame(BreakawayMode mode, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        NewPreview();
    }

    private sealed class Seat
    {
        public readonly int Id;
        public bool Left, Right, Down, Green, Blue, Red;
        public Buttons Pressed, LastButtons;
        public JoystickDirection Pushed, LastStick;
        public (bool R, bool G, bool B, bool Y) LightsShown;
        public int LightsWrittenAt = -999;

        public Seat(int id) => Id = id;

        public CarInput Input => new()
        {
            Steer = (Right ? 1 : 0) - (Left ? 1 : 0),
            Drift = Red,
            Boost = Green,
            Power = Blue,
            Brake = Down,
        };
    }

    public BreakawayMode Mode => mode;
    private int Players => mode == BreakawayMode.Versus ? 2 : 1;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "breakaway-1p";
    public string HighScoreTitle => "BREAKAWAY";
    /// <summary>1P: (7 − place) × 1000 + 250 a takedown + 10 a second under 2:30. Nothing in 2P.</summary>
    public int FinalScore => mode == BreakawayMode.Solo ? finalScore : 0;

    // Read-only views, for tests and tools.
    public int Ticks => tick;
    public BreakawayPhase Phase { get; private set; } = BreakawayPhase.Title;
    public Race? Race { get; private set; }
    public Race? Preview => preview;
    public int TrackIndex => track;
    public IReadOnlyList<Car> Results => results;
    public static int Score(int place, int takedowns, double seconds) => (7 - place) * 1000 + takedowns * 250 + (int)Math.Max(0, 150 - seconds) * 10;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(seats[0], console);

    // Player 2's half of the panel is turned round to face them, so their stick needs no turning.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode == BreakawayMode.Versus) Read(seats[1], console);
    }

    private void Read(Seat s, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        s.Pressed |= buttons & ~s.LastButtons;
        s.Pushed |= stick & ~s.LastStick;
        s.LastButtons = buttons;
        s.LastStick = stick;
        s.Left = stick.IsLeft();
        s.Right = stick.IsRight();
        s.Down = stick.IsDown();
        s.Green = buttons.IsGreenPushed();
        s.Blue = buttons.IsBluePushed();
        s.Red = buttons.IsRedPushed();

        // Written only when they change (each write is a slow I2C transfer), or every half second.
        var lights = Lights(s);
        if (lights == s.LightsShown && tick - s.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: lights.B, yellow: lights.Y);
        s.LightsShown = lights;
        s.LightsWrittenAt = tick;
    }

    /// <summary>Green on menus; Red to choose on the pick screen; in the race Red when the drift is fully
    /// charged, Green when there's nitro to fire, Blue when the power-up is ready.</summary>
    private (bool R, bool G, bool B, bool Y) Lights(Seat s)
    {
        switch (Phase)
        {
            case BreakawayPhase.Title: return (false, true, false, false);
            case BreakawayPhase.Results: return (false, phaseTicks >= ResultsMinTicks, false, false);
        }
        var race = Race;
        if (race == null || s.Id >= race.Players) return (false, false, false, false);
        var c = race.Cars[s.Id];
        if (race.Phase == RacePhase.Pick) return (race.Pick[s.Id] is { Stage: < 2 }, false, false, false);
        if (race.Phase != RacePhase.Race || c.Finished) return (false, false, false, false);
        return (c.Drift && c.DriftTier == 3, c.Nitro >= 0.25, c.Pc >= 1, false);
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
        for (var i = 0; i < Math.Min(ticks, 8); i++) Tick();
        PlayMusic();
    }

    /// <summary>The track's own tune, soft on the title; it steps up once a player starts the last lap, and stops for the results.</summary>
    private void PlayMusic()
    {
        var song = BreakawayMusic.Tracks[track % BreakawayMusic.Tracks.Length];
        if (Phase == BreakawayPhase.Title) music.Play(song, 0, 0.4f);
        else if (Phase == BreakawayPhase.Racing && Race is { } race && race.Phase != RacePhase.Done)
            music.Play(song, race.Cars.Take(race.Players).Any(c => c.D >= (K.LAPS - 1) * race.T.Len) ? 1 : 0, race.Phase == RacePhase.Race ? 0.6f : 0.4f);
    }

    private void Tick()
    {
        tick++;
        phaseTicks++;
        switch (Phase)
        {
            case BreakawayPhase.Title:
                Title();
                break;
            case BreakawayPhase.Racing:
            {
                var race = Race!;
                StepRace(race, new CarInput?[] { seats[0].Input, seats[1].Input }, true);
                var over = race.Phase == RacePhase.Done || race.RaceT > 600;
                if (!over) phaseTicks = 0;
                else if (phaseTicks > AfterRaceTicks) EndRace();
                break;
            }
            case BreakawayPhase.Results:
                StepRace(Race!, null, false);
                var green = seats.Any(s => (s.Pressed & Buttons.Green) != 0);
                if (phaseTicks > ResultsMaxTicks || green && phaseTicks >= ResultsMinTicks) Finish();
                break;
        }
        foreach (var s in seats)
        {
            s.Pressed = Buttons.None;
            s.Pushed = JoystickDirection.None;
        }
    }

    /// <summary>One game tick of the race. In 1P a takedown or a wreck runs the race at 0.35× for a moment.</summary>
    private void StepRace(Race race, CarInput?[]? inputs, bool sound)
    {
        if (Players == 1 && race.Slow > 0)
        {
            slowAcc += SlowFactor;
            if (slowAcc < 1) return;
            slowAcc -= 1;
        }
        else slowAcc = 0;
        race.Update(inputs);
        if (sound) PlayEvents(race);
    }

    private void Title()
    {
        if (preview != null)
        {
            preview.Update(null);
            if (preview.Phase == RacePhase.Done && preview.DoneT > 3 || preview.RaceT > 90) NewPreview();
        }
        var turn = seats.Sum(s => (s.Pushed.IsRight() ? 1 : 0) - (s.Pushed.IsLeft() ? 1 : 0));
        if (turn != 0)
        {
            track = (track + Math.Sign(turn) + Track.Keys.Length) % Track.Keys.Length;
            NewPreview();
            Sfx.Play(Sfx.Swish);
        }
        if (seats.Any(s => (s.Pressed & Buttons.Green) != 0) && phaseTicks > 20)
        {
            Sfx.Play(Sfx.Select);
            StartRace();
        }
    }

    private void NewPreview() => preview = new Race(Track.Keys[track], Players, null, random.Next());

    private void StartRace()
    {
        preview = null;
        var humans = Enumerable.Repeat(true, Players).ToArray();
        Race = new Race(Track.Keys[track], Players, humans, random.Next());
        Phase = BreakawayPhase.Racing;
        phaseTicks = 0;
        slowAcc = 0;
    }

    private void EndRace()
    {
        var race = Race!;
        Phase = BreakawayPhase.Results;
        phaseTicks = 0;
        results = race.Cars.OrderBy(c => c.Finished ? 0 : 1).ThenBy(c => c.Finished ? c.FinishPlace : -c.D).ToList();
        var me = race.Cars[0];
        if (mode == BreakawayMode.Solo) finalScore = Score(PlaceOf(me), me.Takedowns, me.Finished ? me.FinishT : race.RaceT);
    }

    /// <summary>A car's place on the results (its finishing place, or where it was running).</summary>
    public int PlaceOf(Car c) => results.IndexOf(c) + 1;

    private void Finish()
    {
        if (State != GameOverState.None) return;
        Sfx.Play(Sfx.Select);
        if (mode == BreakawayMode.Solo)
        {
            State = GameOverState.EndOfGame;
            return;
        }
        var race = Race!;
        int a = PlaceOf(race.Cars[0]), b = PlaceOf(race.Cars[1]);
        State = a < b ? GameOverState.Player1Wins : b < a ? GameOverState.Player2Wins : GameOverState.Draw;
    }

    // ---------- Sound ----------

    private void PlayEvents(Race race)
    {
        foreach (var e in race.Events)
        {
            // Sounds from a computer car only when it's near a player's car (and quieter further off).
            var near = double.MaxValue;
            for (var i = 0; i < race.Players; i++) near = Math.Min(near, Math.Abs(race.Cars[i].D - (e.Car?.D ?? e.D)));
            var mine = e.Car is { Player: >= 0 };
            var gain = mine ? 1f : (float)Math.Clamp(1.1 - near / 90, 0, 1);
            switch (e.Kind)
            {
                case Ev.Beat: Sfx.Play(Sfx.Beat); break;
                case Ev.Go: Sfx.Play(Sfx.Go); break;
                case Ev.PickMove: Sfx.Play(Sfx.Tick); break;
                case Ev.PickChoose: Sfx.Play(Sfx.Select); break;
                case Ev.Nitro when mine: Sfx.Play(Sfx.Dash, 0.9f); break;
                case Ev.PadBoost when mine: Sfx.Play(Sfx.Whoosh, 0.6f); break;
                case Ev.DriftTier when mine:
                    if (e.Value >= 3) Sfx.Play(Sfx.Combo, 0.7f);
                    else Sfx.Play(Sfx.Pickup, 0.6f, 0.9f + 0.15f * e.Value);
                    break;
                case Ev.DriftBoost when mine: Sfx.Play(Sfx.Dash, 0.7f, 0.9f + 0.1f * e.Value); break;
                case Ev.Land when mine: Sfx.Play(Sfx.Land, e.Value > 0 ? 0.9f : 0.6f); break;
                case Ev.Fall when mine: Sfx.Play(Sfx.Drain, 0.7f); break;
                case Ev.Wreck when gain > 0: Sfx.Play(Sfx.Crash, 0.8f * gain); break;
                case Ev.Explode when gain > 0: Sfx.PlayVaried(Sfx.Explosion, 0.7f * gain); break;
                case Ev.Takedown when mine: Sfx.Play(Sfx.Bonus, 0.8f, e.Value >= 3 ? 1.3f : e.Value == 2 ? 1.15f : 1f); break;
                case Ev.Collapse when gain > 0: Sfx.Play(Sfx.Thud, 0.9f * gain, 0.8f); break;
                case Ev.TowerHit when gain > 0: Sfx.Play(Sfx.BigExplosion, gain); break;
                case Ev.Build when gain > 0: Sfx.Play(Sfx.Spawn, 0.5f * gain); break;
                case Ev.BuildSlab when gain > 0: Sfx.PlayVaried(Sfx.Thud, 0.35f * gain); break;
                case Ev.Power when mine:
                    Sfx.Play(e.Key switch { "rocket" => Sfx.Launch, "shock" => Sfx.Zap, _ => Sfx.PowerUp }, 0.8f);
                    break;
                case Ev.Power when gain > 0.3f && e.Key is "rocket" or "shock": Sfx.Play(e.Key == "rocket" ? Sfx.Launch : Sfx.Zap, 0.4f * gain); break;
                case Ev.Blocked when mine: Sfx.Play(Sfx.Clang, 0.7f); break;
                case Ev.Scrape when mine:
                    var seat = e.Car!.Player;
                    if (tick - scrapeAt[seat] < 12) break;
                    scrapeAt[seat] = tick;
                    Sfx.PlayVaried(Sfx.Scrape, 0.6f);
                    break;
                case Ev.Crane when mine: Sfx.Play(Sfx.Alarm, 0.6f); break;
                case Ev.Maglev: Sfx.Play(Sfx.Whoosh, 0.8f, 0.7f); break;
                case Ev.Jet: Sfx.Play(Sfx.Whoosh, 0.7f, 0.55f); break;
                case Ev.Finish when mine: Sfx.Play(Sfx.Score); break;
                case Ev.Splash when gain > 0.2f: Sfx.PlayVaried(Sfx.Splash, Math.Min(1, e.Value / 16f) * gain); break;
                case Ev.Thunder: Sfx.Play(Sfx.Thud, 0.5f, 0.55f); break;
            }
        }
    }
}
