using System.Diagnostics;
using Core;
using Core.Scores;
using Core.Sounds;
using Kartwheel.Bits;

namespace Kartwheel;

public enum KartwheelMode
{
    /// <summary>One player, a cup of four tracks against seven computer karts, points for every place.</summary>
    GrandPrix,
    /// <summary>
    /// Two players on a split panel, one track or a whole cup, with or without six computer karts.
    /// The last choice on its track list is the battle bowl, which turns the game into <see cref="Battle"/>.
    /// </summary>
    Versus,
    /// <summary>Two players in the Lantern Bowl: three lanterns each, every hit puts one out. Best of three.</summary>
    Battle,
    /// <summary>One player, three laps, three turbo cans and a ghost of the best lap.</summary>
    TimeTrial,
}

public enum KartPhase { Select, Racing, Results, Final }

/// <summary>
/// Kartwheel: an original kart racer. A chase camera over a flat-floor track, hop-and-drift boosts,
/// seven items dealt by position, eight tracks in two cups, and a split panel for two players with
/// player 2's half turned to face them.
///
/// Stick steers (up is gas too), Green gas, Blue brake, Red hop and drift, Yellow item.
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public partial class KartwheelGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed, IHoldYellowToPause
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int AfterRaceTicks = 150, ResultsMinTicks = 60, ResultsMaxTicks = 60 * 12;

    public static readonly string[] SpeedNames = { "EASY", "FAST", "WILD" };
    private static readonly float[] SpeedScales = { .85f, 1f, 1.15f };
    private static readonly float[] BotSkill = { .9f, .95f, .985f };
    public static readonly int[] Points = { 10, 8, 6, 5, 4, 3, 2, 1 };
    private static readonly string[] CupNames = { "EMBER CUP", "STORM CUP" };

    private KartwheelMode mode;
    private const int BowlPick = 10;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { new(0), new(1) };
    private double lastMs = double.NaN, accumulatedMs;
    private readonly MusicLoop music = new();
    private int tick, phaseTicks;

    private Race? preview;
    private int cup, speed = 1, pick, raceNo, round;
    private bool bots = true, newRecord;
    private TrackDef[] schedule = Array.Empty<TrackDef>();
    private readonly Dictionary<string, int> points = new();
    private readonly int[] roundWins = new int[8];
    private List<ResultRow> results = new();
    private int finalScore;

    public KartwheelGame(KartwheelMode mode = KartwheelMode.GrandPrix, Func<double>? clockMs = null, Random? random = null)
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

    public sealed record ResultRow(string Name, int Body, bool Human, int HumanIndex, int Place, int Gain, int Total);

    private sealed class Seat
    {
        public readonly int Id;
        public bool Left, Right, Up, Green, Blue, Red, Yellow;
        public Buttons Pressed, LastButtons;
        public JoystickDirection Pushed, LastStick;
        public (bool R, bool G, bool B, bool Y) LightsShown;
        public int LightsWrittenAt = -999;

        public Seat(int id) => Id = id;

        public KartInput Input => new()
        {
            Steer = (Right ? 1 : 0) - (Left ? 1 : 0),
            Gas = Green || Up,
            Brake = Blue,
            Drift = Red,
            Item = Yellow,
        };
    }

    public KartwheelMode Mode => mode;
    public bool TwoSeats => mode is KartwheelMode.Versus or KartwheelMode.Battle;
    private int Humans => TwoSeats ? 2 : 1;
    private RaceKind Kind => mode switch
    {
        KartwheelMode.Battle => RaceKind.Battle,
        KartwheelMode.TimeTrial => RaceKind.TimeTrial,
        _ => RaceKind.Race,
    };

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => cup == 0 ? "kartwheel-gp-ember" : "kartwheel-gp-storm";
    public string HighScoreTitle => CupNames[cup];
    /// <summary>Grand Prix only: the cup points. The other modes have no table, and 0 never qualifies.</summary>
    public int FinalScore => mode == KartwheelMode.GrandPrix ? finalScore : 0;

    // Read-only views, for tests and tools.
    public int Ticks => tick;
    public KartPhase Phase { get; private set; } = KartPhase.Select;
    public Race? Race { get; private set; }
    public int RaceNumber => raceNo;
    public int RaceCount => schedule.Length;
    public IReadOnlyList<ResultRow> Results => results;
    public int Points0(string name) => points.TryGetValue(name, out var p) ? p : 0;
    public int RoundWins(int kartId) => roundWins[kartId];
    public bool NewRecord => newRecord;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(seats[0], console);

    // Player 2's half of the panel is turned round to face them, so their stick needs no turning.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (TwoSeats) Read(seats[1], console);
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
        s.Up = stick.IsUp();
        s.Green = buttons.IsGreenPushed();
        s.Blue = buttons.IsBluePushed();
        s.Red = buttons.IsRedPushed();
        s.Yellow = buttons.IsYellowPushed();

        // Written only when they change (each write is a slow I2C transfer), or every half second.
        var lights = Lights(s);
        if (lights == s.LightsShown && tick - s.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: lights.B, yellow: lights.Y);
        s.LightsShown = lights;
        s.LightsWrittenAt = tick;
    }

    /// <summary>Green: go (or continue). Yellow: an item is ready. Red: the drift is fully charged.</summary>
    private (bool R, bool G, bool B, bool Y) Lights(Seat s)
    {
        if (Phase == KartPhase.Select) return (false, true, false, false);
        if (Phase != KartPhase.Racing) return (false, phaseTicks >= ResultsMinTicks, false, false);
        var k = KartOf(s.Id);
        if (Race == null || k == null) return (false, false, false, false);
        if (!Race.Started) return (false, Race.CountLeft <= 60, false, false);
        if (k.Finished || k.Out) return (false, false, false, false);
        var item = Race.Kind == RaceKind.TimeTrial ? k.Turbos > 0 : k.Item != ItemKind.None && k.Roll == 0;
        return (k.Drift != 0 && k.DriftLevel == 3, true, false, item);
    }

    public Kart? KartOf(int seat) => Race?.Karts.FirstOrDefault(k => k.Human == seat);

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

    /// <summary>The track's tune, soft in the picker and on the grid; it steps up for a player's last lap (or last lantern), and stops for the results.</summary>
    private void PlayMusic()
    {
        if (Phase == KartPhase.Select) music.Play(KartwheelMusic.For(Array.IndexOf(Track.All, SelectedTrack)), 0, 0.35f);
        else if (Phase == KartPhase.Racing && Race is { Over: false } race)
        {
            var tense = race.Karts.Any(k => k.IsHuman && !k.Finished && !k.Out && (race.Kind == RaceKind.Battle ? k.Lanterns == 1 : k.Lap >= Race.Laps));
            music.Play(KartwheelMusic.For(Array.IndexOf(Track.All, race.Track.Def)), tense ? 1 : 0, race.Started ? 0.6f : 0.35f);
        }
    }

    private void Tick()
    {
        tick++;
        phaseTicks++;
        switch (Phase)
        {
            case KartPhase.Select:
                Select();
                break;
            case KartPhase.Racing:
                var race = Race!;
                race.Step(new[] { seats[0].Input, seats[1].Input });
                if (!race.Over) phaseTicks = 0;
                else if (phaseTicks > AfterRaceTicks) EndRace();
                break;
            case KartPhase.Results:
            case KartPhase.Final:
                Race?.Step(new KartInput[2]);
                var green = seats.Any(s => (s.Pressed & Buttons.Green) != 0);
                if (phaseTicks > ResultsMaxTicks || green && phaseTicks >= ResultsMinTicks) Continue();
                break;
        }
        foreach (var s in seats)
        {
            s.Pressed = Buttons.None;
            s.Pushed = JoystickDirection.None;
        }
    }

    private void Select()
    {
        if (preview != null)
        {
            preview.Step(new KartInput[2]);
            if (preview.Over || preview.Tick > 60 * 90) NewPreview();
        }
        var turn = seats.Sum(s => (s.Pushed.IsRight() ? 1 : 0) - (s.Pushed.IsLeft() ? 1 : 0));
        var flip = seats.Sum(s => (s.Pushed.IsUp() ? 1 : 0) - (s.Pushed.IsDown() ? 1 : 0));
        var changed = false;
        switch (mode)
        {
            case KartwheelMode.GrandPrix:
                if (turn != 0) { cup = 1 - cup; changed = true; }
                if (flip != 0)
                {
                    var was = speed;
                    speed = Math.Clamp(speed + flip, 0, 2);
                    if (speed != was) Sfx.Play(Sfx.Tick);
                }
                break;
            case KartwheelMode.TimeTrial:
                if (turn != 0) { pick = (pick + turn + 8) % 8; changed = true; }
                break;
            case KartwheelMode.Versus:
                if (turn != 0) { pick = (pick + turn + 11) % 11; changed = true; }
                if (flip != 0) { bots = !bots; Sfx.Play(Sfx.Tick); }
                break;
            case KartwheelMode.Battle:
                if (turn != 0 || flip != 0) { bots = !bots; Sfx.Play(Sfx.Tick); }
                break;
        }
        if (changed) { NewPreview(); Sfx.Play(Sfx.Swish); }
        if (seats.Any(s => (s.Pressed & Buttons.Green) != 0) && phaseTicks > 20)
        {
            Sfx.Play(Sfx.Select);
            StartRaces();
        }
    }

    private TrackDef SelectedTrack => mode switch
    {
        KartwheelMode.GrandPrix => (cup == 0 ? Track.EmberCup : Track.StormCup)[0],
        KartwheelMode.Battle => Track.Bowl,
        KartwheelMode.Versus when pick == BowlPick => Track.Bowl,
        _ => pick < 8 ? Track.All[pick] : (pick == 8 ? Track.EmberCup : Track.StormCup)[0],
    };

    private string SelectedName => mode switch
    {
        KartwheelMode.GrandPrix => CupNames[cup],
        KartwheelMode.Versus when pick == 8 || pick == 9 => CupNames[pick - 8],
        _ => SelectedTrack.Name,
    };

    private void NewPreview()
    {
        var def = SelectedTrack;
        preview = new Race(def, def.Arena ? RaceKind.Battle : RaceKind.Race, 0, def.Arena ? 4 : 8, 1, random.Next());
    }

    /// <summary>The battle bowl: either the mode itself, or picked from the end of the 2P track list.</summary>
    private bool BattlePicked => mode == KartwheelMode.Battle || mode == KartwheelMode.Versus && pick == BowlPick;

    private void StartRaces()
    {
        if (BattlePicked) mode = KartwheelMode.Battle;
        schedule = mode switch
        {
            KartwheelMode.GrandPrix => cup == 0 ? Track.EmberCup : Track.StormCup,
            KartwheelMode.Versus when pick is 8 or 9 => pick == 8 ? Track.EmberCup : Track.StormCup,
            KartwheelMode.Battle => new[] { Track.Bowl, Track.Bowl, Track.Bowl },
            _ => new[] { Track.All[pick] },
        };
        raceNo = 0;
        round = 0;
        points.Clear();
        Array.Clear(roundWins);
        preview = null;
        Begin(schedule[0]);
    }

    private void Begin(TrackDef def)
    {
        var botCount = mode switch
        {
            KartwheelMode.GrandPrix => 7,
            KartwheelMode.Versus => bots ? 6 : 0,
            KartwheelMode.Battle => bots ? 2 : 0,
            _ => 0,
        };
        var scale = mode == KartwheelMode.GrandPrix ? SpeedScales[speed] : 1;
        var skill = mode == KartwheelMode.GrandPrix ? BotSkill[speed] : BotSkill[1];
        Race = new Race(def, Kind, Humans, botCount, scale, random.Next(), skill);
        if (mode == KartwheelMode.TimeTrial) Race.Ghost = Records.LoadGhost(def.Key);
        newRecord = false;
        Phase = KartPhase.Racing;
        phaseTicks = 0;
    }

    private void EndRace()
    {
        var race = Race!;
        Phase = KartPhase.Results;
        phaseTicks = 0;
        switch (mode)
        {
            case KartwheelMode.TimeTrial:
                var me = race.Karts[0];
                var saved = Records.BestLap(race.Track.Def.Key);
                if (race.Ghost != null && me.BestLap > 0 && (saved == 0 || race.Ghost.Count < saved))
                {
                    Records.SaveGhost(race.Track.Def.Key, race.Ghost);
                    newRecord = true;
                }
                break;
            case KartwheelMode.Battle:
                if (race.Winner is { } w) roundWins[w.Id]++;
                break;
            default:
                results = race.Karts.OrderBy(k => k.Place).Select(k =>
                {
                    var gain = Points[Math.Clamp(k.Place - 1, 0, 7)];
                    points[k.Driver.Name] = Points0(k.Driver.Name) + gain;
                    return new ResultRow(k.Driver.Name, k.Driver.Body, k.IsHuman, k.Human, k.Place, gain, points[k.Driver.Name]);
                }).ToList();
                break;
        }
    }

    private void Continue()
    {
        Sfx.Play(Sfx.Select);
        phaseTicks = 0;
        if (Phase == KartPhase.Final)
        {
            Finish();
            return;
        }
        switch (mode)
        {
            case KartwheelMode.TimeTrial:
                Finish();
                return;
            case KartwheelMode.Battle:
                round++;
                if (roundWins.Max() >= 2 || round >= 5) Finish();
                else Begin(Track.Bowl);
                return;
            default:
                raceNo++;
                if (raceNo < schedule.Length) Begin(schedule[raceNo]);
                else if (schedule.Length > 1) Phase = KartPhase.Final;
                else Finish();
                return;
        }
    }

    private void Finish()
    {
        if (State != GameOverState.None) return;
        switch (mode)
        {
            case KartwheelMode.GrandPrix:
                finalScore = Points0(Kart.Drivers[3].Name);
                State = GameOverState.EndOfGame;
                break;
            case KartwheelMode.TimeTrial:
                State = GameOverState.EndOfGame;
                break;
            case KartwheelMode.Battle:
            {
                var p1 = Race!.Karts.First(k => k.Human == 0).Id;
                var p2 = Race.Karts.First(k => k.Human == 1).Id;
                var best = roundWins.Max();
                State = roundWins[p1] == best && roundWins[p2] < best ? GameOverState.Player1Wins
                    : roundWins[p2] == best && roundWins[p1] < best ? GameOverState.Player2Wins
                    : GameOverState.Draw;
                break;
            }
            default:
            {
                int a, b;
                if (schedule.Length > 1)
                {
                    a = -Points0(Kart.Drivers[3].Name);
                    b = -Points0(Kart.Drivers[1].Name);
                }
                else
                {
                    a = KartOf(0)!.Place;
                    b = KartOf(1)!.Place;
                }
                State = a < b ? GameOverState.Player1Wins : b < a ? GameOverState.Player2Wins : GameOverState.Draw;
                break;
            }
        }
    }
}
