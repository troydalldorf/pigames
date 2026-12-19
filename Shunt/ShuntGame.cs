using System.Diagnostics;
using Core;
using Core.Scores;
using Core.Sounds;
using Shunt.Bits;

namespace Shunt;

public enum ShuntMode
{
    /// <summary>One player: Shift (the 40 rooms) or Night Run, picked on the opening screen.</summary>
    Solo,
    /// <summary>Two robots, one room, pallets that need both. Undo is shared.</summary>
    Coop,
    /// <summary>Orange against blue in one room, real time, best of three rounds.</summary>
    Duel,
}

public enum ShuntRun { Shift, NightRun }

public enum ShuntPhase
{
    Pick,      // 1P: Shift room or Night Run. Co-op: the room.
    Card,      // A title card: the yard's name, NIGHT RUN, CO-OP, or the duel's round.
    Intro,     // The room builds itself (duel: 3-2-1).
    Play,
    Clear,     // The light show.
    Bonus,     // The bonus count, pinball style.
    Jackpot,   // A yard (or the co-op set) finished.
    RoundOver, // Duel: who took the round.
    Over,      // The last card, then the game reports its result.
}

/// <summary>
/// Shunt: an original box-pushing puzzle for the 64x64 panel. A yard robot shoves crates onto lamp
/// sockets; a seated crate lights up. Push, never pull. Pits swallow crates (and are filled by them),
/// crates slide on ice, Night Yard rooms are dark but for your headlamp and the crates you've lit.
///
///   Stick: step (hold to keep walking). Red: undo, hold to rewind. Green: hold to restart the room.
///   Blue: a hint (the walk to the next push); it costs the room's third star. Yellow: the arcade's pause.
///
/// 1P SHIFT: 40 rooms in four yards (Dockside, Sinkholes, Cold Store, Night Yard). Par is the solver's
/// fewest moves; stars for beating it, saved. A run plays from the picked room to the end of its yard.
/// 1P NIGHT RUN: generated rooms against the clock; each clear buys time.
/// CO-OP: two robots, 12 rooms with pallets: two-cell crates one robot can push end-on but that need
/// both pushing on the same beat to go sideways.
/// DUEL: orange (player 1) against blue (player 2) in one room. Seat all yours first. Real time, no undo;
/// a crate jammed in a corner for a moment pops back to its start. Best of three.
///
/// Runs in fixed 30-per-second steps timed by a clock.
/// </summary>
public sealed partial class ShuntGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;

    // Movement (steps of 1/30 s).
    public const int WalkSteps = 3;
    public const int SlideStepsPerCell = 2;
    private const int RepeatDelay = 7;
    private const int RepeatEvery = 4;
    private const int RewindDelay = 9;
    private const int RewindEvery = 2;
    public const int RestartHold = 30;
    private const int LeanWindow = 9;
    private const int ComboWindow = 8;        // moves between seats that still count as a combo

    // Phases.
    private const int CardSteps = 60;
    private const int CountdownSteps = 90;
    public const int ClearSteps = 54;
    private const int BonusLineSteps = 16;
    private const int BonusHoldSteps = 75;
    private const int JackpotSteps = 150;
    private const int RoundOverSteps = 80;
    private const int OverSteps = 90;

    public const int NightStartSeconds = 180;
    public const int NightHintSeconds = 10;
    public const int DuelRoundSeconds = 90;
    public const int DuelTarget = 2;
    private const int RespawnSteps = 45;

    /// <summary>Tests set this so hints and the stuck check run at once instead of on a worker thread.</summary>
    public static bool Inline { get; set; }

    private readonly ShuntMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { null!, new(), new() };

    private double lastMs = double.NaN;
    private readonly MusicLoop music = new();
    private double accumulatedMs;
    private int step;
    private int phaseAt;
    private GameOverState result = GameOverState.EndOfGame;

    // Picker.
    private int pickRow;
    private int pickRoom;

    // The room being played.
    private Yard yard = null!;
    private YardState room = null!;
    private Stats stats;
    private readonly Stack<(YardState State, Stats Stats)> history = new();
    private int roomIndex;
    private int roomStartStep;
    private int undosUsed;
    private bool hinted;
    private Theme theme;

    // The run.
    private ShuntRun run;
    private int score;
    private int nightCleared;
    private int nightLeft;
    private Task<Generator.Made?>? nextNight;
    private readonly List<(string Label, int Value)> tally = new();
    private int tallyTotal;
    private int lastStars;
    private int lastBonusSeconds;
    private int[] stars = new int[Rooms.Shift.Length];
    private int coopReached;

    // Duel.
    private readonly int[] wins = new int[3];
    private int duelRound;
    private int duelLeft;
    private int roundWinner;
    private int[] duelOrder = Array.Empty<int>();
    private readonly Dictionary<int, int> jammedSince = new();

    // Hints and the stuck check, worked out off the game's thread.
    private int version;
    private Task<Solution>? hintTask;
    private int hintVersion;
    private Task<Solution>? stuckTask;
    private int stuckVersion;
    private int[] hintPath = Array.Empty<int>();
    private int hintAt = -1;
    private bool stuck;
    private int stuckAt;

    private struct Stats
    {
        public int Moves, Pushes, Combo, BestCombo, LastSeatMove, Seats;
    }

    private sealed class Seat
    {
        public int HeldDir = -1, PendingDir = -1, HeldSteps;
        public bool Red, Green, Blue;
        public bool RedWas = true, GreenWas = true, BlueWas = true;
        public bool PendingRed, PendingGreen, PendingBlue;
        public int RedHeld, GreenHeld;
        public (bool, bool, bool, bool)? LightShown;
        public int LightWrittenAt = int.MinValue;
    }

    public enum Theme { Dockside, Sinkholes, ColdStore, NightYard, Arena }

    /// <param name="mode">Which game.</param>
    /// <param name="run">1P only: skip the picker and play this (for tests and tools).</param>
    /// <param name="startRoom">With <paramref name="run"/> Shift (or co-op): the room to start in.</param>
    public ShuntGame(ShuntMode mode = ShuntMode.Solo, ShuntRun? run = null, int startRoom = 0,
        Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        stars = LoadStars();
        coopReached = LoadCoop();
        switch (mode)
        {
            case ShuntMode.Solo:
                pickRoom = Math.Min(FirstUnstarred(), Rooms.Shift.Length - 1);
                Enter(ShuntPhase.Pick);
                PreviewPick();
                if (run != null)
                {
                    pickRow = run == ShuntRun.Shift ? 0 : 1;
                    pickRoom = Math.Clamp(startRoom, 0, Rooms.Shift.Length - 1);
                    StartSolo();
                }
                break;
            case ShuntMode.Coop:
                pickRoom = Math.Min(coopReached, Rooms.Coop.Length - 1);
                Enter(ShuntPhase.Pick);
                PreviewPick();
                if (run != null)
                {
                    pickRoom = Math.Clamp(startRoom, 0, Rooms.Coop.Length - 1);
                    StartCoop();
                }
                break;
            case ShuntMode.Duel:
                duelOrder = Enumerable.Range(0, Rooms.Duel.Length).OrderBy(_ => this.random.Next()).ToArray();
                NewDuelRound();
                break;
        }
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // ---------- Read-only views, for tests and tools ----------

    public ShuntMode Mode => mode;
    public ShuntRun Run => run;
    public ShuntPhase Phase { get; private set; }
    public int Steps => step;
    public int PhaseSteps => step - phaseAt;
    public Yard Yard => yard;
    public YardState Room => room;
    public int RoomIndex => roomIndex;
    public int Moves => stats.Moves;
    public int Pushes => stats.Pushes;
    public int BestCombo => stats.BestCombo;
    public int Score => score;
    public bool Hinted => hinted;
    public bool Stuck => stuck;
    public int UndoDepth => history.Count;
    public int NightCleared => nightCleared;
    public int NightSecondsLeft => (nightLeft + StepsPerSecond - 1) / StepsPerSecond;
    public int DuelSecondsLeft => (duelLeft + StepsPerSecond - 1) / StepsPerSecond;
    public int Wins(int player) => wins[player];
    public int DuelRound => duelRound;
    public int StarsFor(int room) => stars[room];
    public int LastStars => lastStars;
    public int PickRow => pickRow;
    public int PickRoom => pickRoom;
    public IReadOnlyList<(string Label, int Value)> Tally => tally;
    public int[] HintPath => hintPath;
    public bool Busy(int bot) => step < botAnims[bot].Start + botAnims[bot].Dur;
    public int Players => mode == ShuntMode.Solo ? 1 : 2;

    /// <summary>True for the player sitting across the box: their stick is turned round.</summary>
    public bool Inverted(int player) => player == 2 && mode != ShuntMode.Solo;

    public bool CanAct(int player) => Phase switch
    {
        ShuntPhase.Pick => player == 1,
        ShuntPhase.Play => player <= Players,
        ShuntPhase.Card or ShuntPhase.Bonus or ShuntPhase.Jackpot => player == 1,
        _ => false,
    };

    // ---------- High scores and saved progress ----------

    public string HighScoreKey => mode switch
    {
        ShuntMode.Coop => "shunt-coop",
        ShuntMode.Duel => "shunt-duel",
        _ => run == ShuntRun.Shift ? "shunt-shift" : "shunt-night",
    };

    public string HighScoreTitle => mode == ShuntMode.Coop ? "SHUNT CO-OP" : run == ShuntRun.Shift ? "SHUNT SHIFT" : "SHUNT NIGHT RUN";
    public int FinalScore => mode == ShuntMode.Duel ? 0 : score;

    private static string DataFile(string name) => Path.Combine(Path.GetDirectoryName(HighScoreTable.Directory)!, name);

    private static int[] LoadStars()
    {
        var s = new int[Rooms.Shift.Length];
        try
        {
            var f = DataFile("shunt-stars.txt");
            if (!File.Exists(f)) return s;
            var text = File.ReadAllText(f).Trim();
            for (var i = 0; i < Math.Min(text.Length, s.Length); i++) s[i] = Math.Clamp(text[i] - '0', 0, 3);
        }
        catch (Exception) { }
        return s;
    }

    private void SaveStars()
    {
        try
        {
            var f = DataFile("shunt-stars.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, string.Concat(stars.Select(x => (char)('0' + x))));
        }
        catch (Exception e) { Console.WriteLine($"Shunt: couldn't save stars: {e.Message}"); }
    }

    private static int LoadCoop()
    {
        try
        {
            var f = DataFile("shunt-coop.txt");
            return File.Exists(f) && int.TryParse(File.ReadAllText(f).Trim(), out var r) ? Math.Clamp(r, 0, Rooms.Coop.Length - 1) : 0;
        }
        catch (Exception) { return 0; }
    }

    private void SaveCoop()
    {
        try
        {
            var f = DataFile("shunt-coop.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, coopReached.ToString());
        }
        catch (Exception e) { Console.WriteLine($"Shunt: couldn't save co-op progress: {e.Message}"); }
    }

    private int FirstUnstarred()
    {
        for (var i = 0; i < stars.Length; i++)
            if (stars[i] == 0) return i;
        return 0;
    }

    /// <summary>A Shift room can be picked once the room before it has a star; each yard's first room always can.</summary>
    public bool Unlocked(int room) => room == 0 || room % Rooms.RoomsPerYard == 0 || stars[room - 1] > 0;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode != ShuntMode.Solo) PlayerInput(2, console);
    }

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        if (CanAct(player))
        {
            var stick = console.ReadJoystick();
            var buttons = console.ReadButtons();
            var dir = Direction(stick, seat);
            if (dir >= 0 && Inverted(player)) dir = (dir + 2) % 4;
            if (dir >= 0 && dir != seat.HeldDir) seat.PendingDir = dir;
            seat.HeldDir = dir;
            seat.Green = buttons.IsGreenPushed();
            seat.Red = buttons.IsRedPushed();
            seat.Blue = buttons.IsBluePushed();
            if (seat.Green && !seat.GreenWas) seat.PendingGreen = true;
            if (seat.Red && !seat.RedWas) seat.PendingRed = true;
            if (seat.Blue && !seat.BlueWas) seat.PendingBlue = true;
            seat.GreenWas = seat.Green;
            seat.RedWas = seat.Red;
            seat.BlueWas = seat.Blue;
        }
        else
        {
            // A press has to start while you can act: one held through a change of phase doesn't count.
            seat.HeldDir = seat.PendingDir = -1;
            seat.Green = seat.Red = seat.Blue = false;
            seat.PendingGreen = seat.PendingRed = seat.PendingBlue = false;
            seat.GreenWas = seat.RedWas = seat.BlueWas = true;
            seat.RedHeld = seat.GreenHeld = 0;
        }

        var lights = Lights(player);
        if (lights == seat.LightShown && step - seat.LightWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(lights.Red, lights.Green, lights.Blue, lights.Yellow);
        seat.LightShown = lights;
        seat.LightWrittenAt = step;
    }

    // One direction at a time: on a diagonal keep whichever half was already held, else go sideways.
    private static int Direction(JoystickDirection stick, Seat seat)
    {
        int dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        int dy = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        if (dx != 0 && dy != 0)
        {
            if (seat.HeldDir is 0 or 2 && (seat.HeldDir == 0) == (dy < 0)) return seat.HeldDir;
            return dx > 0 ? 1 : 3;
        }
        if (dy != 0) return dy < 0 ? 0 : 2;
        if (dx != 0) return dx > 0 ? 1 : 3;
        return -1;
    }

    private (bool Red, bool Green, bool Blue, bool Yellow) Lights(int player)
    {
        if (!CanAct(player)) return (false, false, false, false);
        if (Phase != ShuntPhase.Play) return (false, true, false, false);
        var undo = mode != ShuntMode.Duel && history.Count > 0;
        var restart = mode != ShuntMode.Duel && stats.Moves > 0;
        var hint = mode == ShuntMode.Solo && hintTask == null;
        return (undo || stuck && undo, restart, hint, false);
    }

    /// <summary>A move asked for this step: a fresh push now, or a held one once it starts repeating.</summary>
    private static int NextMove(Seat seat)
    {
        if (seat.PendingDir >= 0)
        {
            var d = seat.PendingDir;
            seat.PendingDir = -1;
            seat.HeldSteps = 0;
            return d;
        }
        if (seat.HeldDir < 0)
        {
            seat.HeldSteps = 0;
            return -1;
        }
        seat.HeldSteps++;
        return seat.HeldSteps >= RepeatDelay && (seat.HeldSteps - RepeatDelay) % RepeatEvery == 0 ? seat.HeldDir : -1;
    }

    // ---------- Update ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - StepMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var steps = (int)Math.Round(accumulatedMs / StepMs);
        accumulatedMs -= steps * StepMs;
        for (var i = 0; i < Math.Min(steps, 3) && State == GameOverState.None; i++) Step();
        PlayMusic();
    }

    /// <summary>The yard's shuffle, kept low; quicker in a duel and for the last half minute of a Night Run. Silent on the last card.</summary>
    private void PlayMusic()
    {
        if (State != GameOverState.None || Phase == ShuntPhase.Over) return;
        var night = mode == ShuntMode.Solo && Phase != ShuntPhase.Pick && run == ShuntRun.NightRun;
        var yardNo = night ? ShuntMusic.Yards.Length - 1 : mode == ShuntMode.Solo ? (Phase == ShuntPhase.Pick ? pickRoom : roomIndex) / Rooms.RoomsPerYard : 0;
        var tense = Phase == ShuntPhase.Play && (mode == ShuntMode.Duel || night && NightSecondsLeft <= 30);
        music.Play(ShuntMusic.Yards[Math.Clamp(yardNo, 0, ShuntMusic.Yards.Length - 1)], tense ? 1 : 0, Phase == ShuntPhase.Play ? 0.5f : 0.35f);
    }

    private void Step()
    {
        step++;
        UpdateEffects();
        var since = step - phaseAt;
        switch (Phase)
        {
            case ShuntPhase.Pick:
                PickStep();
                break;
            case ShuntPhase.Card:
                if (since >= CardSteps || seats[1].PendingGreen && since > 15) BeginRoom();
                ClearPresses();
                break;
            case ShuntPhase.Intro:
                if (since >= IntroLength())
                {
                    Enter(ShuntPhase.Play);
                    roomStartStep = step;
                    if (mode == ShuntMode.Duel) Sfx.Play(Sfx.Go);
                }
                else if (mode == ShuntMode.Duel && since % StepsPerSecond == 0) Sfx.Play(Sfx.Beat);
                break;
            case ShuntPhase.Play:
                PlayStep();
                break;
            case ShuntPhase.Clear:
                ClearShowStep(since);
                if (since >= ClearSteps) EnterBonus();
                break;
            case ShuntPhase.Bonus:
                BonusStep(since);
                break;
            case ShuntPhase.Jackpot:
                JackpotStep(since);
                if (since >= JackpotSteps || seats[1].PendingGreen && since > 60)
                {
                    result = mode == ShuntMode.Coop ? GameOverState.TeamWins : GameOverState.Player1Wins;
                    Enter(ShuntPhase.Over);
                }
                ClearPresses();
                break;
            case ShuntPhase.RoundOver:
                if (since >= RoundOverSteps)
                {
                    if (wins[1] >= DuelTarget || wins[2] >= DuelTarget)
                    {
                        result = wins[1] > wins[2] ? GameOverState.Player1Wins : GameOverState.Player2Wins;
                        Enter(ShuntPhase.Over);
                    }
                    else NewDuelRound();
                }
                break;
            case ShuntPhase.Over:
                if (since >= OverSteps) State = result;
                break;
        }
    }

    private void ClearPresses()
    {
        for (var p = 1; p <= 2; p++) seats[p].PendingGreen = seats[p].PendingRed = seats[p].PendingBlue = false;
    }

    private void Enter(ShuntPhase phase)
    {
        Phase = phase;
        phaseAt = step;
    }

    private int IntroLength() => mode == ShuntMode.Duel ? CountdownSteps : yard.Width + yard.Height + 12;

    // ---------- The picker ----------

    private void PickStep()
    {
        var seat = seats[1];
        var d = NextMove(seat);
        var rooms = mode == ShuntMode.Solo ? Rooms.Shift.Length : coopReached + 1;
        if (mode == ShuntMode.Solo && d is 0 or 2)
        {
            var row = Math.Clamp(pickRow + (d == 0 ? -1 : 1), 0, 1);
            if (row != pickRow)
            {
                Sfx.Play(Sfx.Tick);
                pickRow = row;
                PreviewPick();
            }
        }
        if (d is 1 or 3 && (mode == ShuntMode.Coop || pickRow == 0))
        {
            var dir = d == 1 ? 1 : -1;
            var r = pickRoom;
            do r = (r + dir + rooms) % rooms;
            while (mode == ShuntMode.Solo && !Unlocked(r));
            if (r != pickRoom)
            {
                pickRoom = r;
                Sfx.Play(Sfx.Tick);
                PreviewPick();
            }
        }
        if (seat.PendingGreen)
        {
            seat.PendingGreen = false;
            Sfx.Play(Sfx.Select);
            if (mode == ShuntMode.Coop) StartCoop();
            else StartSolo();
        }
        seat.PendingRed = seat.PendingBlue = false;
    }

    /// <summary>The picker shows the chosen room and its yard's scene behind it.</summary>
    private void PreviewPick()
    {
        if (mode == ShuntMode.Coop)
        {
            yard = Rooms.Coop[pickRoom];
            theme = CoopTheme(pickRoom);
        }
        else if (pickRow == 0)
        {
            yard = Rooms.Shift[pickRoom];
            theme = (Theme)(pickRoom / Rooms.RoomsPerYard);
        }
        else
        {
            yard = Rooms.Shift[0];
            theme = Theme.NightYard;
        }
        room = yard.Start.Clone();
        power = mode == ShuntMode.Solo && pickRow == 0 ? YardPower(pickRoom / Rooms.RoomsPerYard) : 0.5f;
    }

    private static Theme CoopTheme(int room) => (Theme)(room / 3 % 4);

    private float YardPower(int yardNumber)
    {
        var lit = 0;
        for (var i = 0; i < Rooms.RoomsPerYard; i++)
            if (stars[yardNumber * Rooms.RoomsPerYard + i] > 0) lit++;
        return lit / (float)Rooms.RoomsPerYard;
    }

    // ---------- Starting rooms ----------

    private void StartSolo()
    {
        run = pickRow == 0 ? ShuntRun.Shift : ShuntRun.NightRun;
        score = 0;
        shownScore = 0;
        nightCleared = 0;
        if (run == ShuntRun.Shift)
        {
            roomIndex = pickRoom;
            SetRoom(Rooms.Shift[roomIndex], (Theme)(roomIndex / Rooms.RoomsPerYard));
            power = YardPower(roomIndex / Rooms.RoomsPerYard);
        }
        else
        {
            nightLeft = NightStartSeconds * StepsPerSecond;
            var made = MakeNight(0, TimeSpan.FromMilliseconds(250));
            SetRoom(made!.Yard, Theme.Dockside);
            power = 0;
        }
        Enter(ShuntPhase.Card);
        CardEffect();
    }

    private void StartCoop()
    {
        score = 0;
        shownScore = 0;
        roomIndex = pickRoom;
        SetRoom(Rooms.Coop[roomIndex], CoopTheme(roomIndex));
        power = 0;
        Enter(ShuntPhase.Card);
        CardEffect();
    }

    private void NewDuelRound()
    {
        duelRound++;
        var r = duelOrder[(duelRound - 1) % duelOrder.Length];
        roomIndex = r;
        SetRoom(Rooms.Duel[r], Theme.Arena);
        duelLeft = DuelRoundSeconds * StepsPerSecond;
        roundWinner = 0;
        jammedSince.Clear();
        Enter(ShuntPhase.Card);
        CardEffect();
    }

    private void SetRoom(Yard y, Theme t)
    {
        yard = y;
        theme = t;
        room = y.Start.Clone();
        stats = default;
        history.Clear();
        undosUsed = 0;
        hinted = false;
        version++;
        hintTask = null;
        stuckTask = null;
        hintPath = Array.Empty<int>();
        stuck = false;
        ClearRoomEffects();
    }

    /// <summary>From a card (or the next room straight after the bonus) into the room's build-in.</summary>
    private void BeginRoom()
    {
        Enter(ShuntPhase.Intro);
        IntroEffect();
    }

    private Generator.Made? MakeNight(int cleared, TimeSpan budget)
    {
        var rng = new Random(random.Next());
        var shapes = Rooms.NightShapes;
        var crates = Math.Min(5, 2 + cleared / 2);
        for (var tries = 0; tries < 8; tries++)
        {
            var shape = shapes[rng.Next(shapes.Length)];
            if (rng.Next(2) == 0) shape = Rooms.Mirror(shape);
            var dark = cleared % 4 == 3;
            var made = Generator.Pull(shape, crates, rng, budget, 2, 30_000, $"NIGHT {cleared + 1}", dark);
            if (made != null) return made;
        }
        return Generator.Pull(Rooms.NightShapes[0], 2, rng, budget, 1, 30_000, $"NIGHT {cleared + 1}");
    }

    // ---------- Playing ----------

    private void PlayStep()
    {
        PollWork();
        if (mode == ShuntMode.Solo && run == ShuntRun.NightRun)
        {
            if (nightLeft is > 0 and <= 10 * StepsPerSecond && nightLeft % StepsPerSecond == 0)
                Sfx.Play((nightLeft / StepsPerSecond) % 2 == 0 ? Sfx.TickTock : Sfx.Tock);
            if (--nightLeft <= 0)
            {
                nightLeft = 0;
                result = GameOverState.EndOfGame;
                TimeUpEffect();
                Enter(ShuntPhase.Over);
                return;
            }
        }
        if (mode == ShuntMode.Duel)
        {
            if (duelLeft is > 0 and <= 10 * StepsPerSecond && duelLeft % StepsPerSecond == 0) Sfx.Play(Sfx.Tock);
            if (--duelLeft <= 0)
            {
                int a = Rules.DuelSeated(yard, room, CrateKind.Orange), b = Rules.DuelSeated(yard, room, CrateKind.Blue);
                EndRound(a > b ? 1 : b > a ? 2 : 0);
                return;
            }
            DuelJams();
        }
        for (var p = 1; p <= Players && Phase == ShuntPhase.Play; p++) SeatStep(p);
    }

    private void SeatStep(int p)
    {
        var seat = seats[p];
        var bot = p - 1;
        if (mode != ShuntMode.Duel)
        {
            // Red: tap to undo, hold to rewind.
            if (seat.PendingRed)
            {
                seat.PendingRed = false;
                Undo();
            }
            seat.RedHeld = seat.Red ? seat.RedHeld + 1 : 0;
            Rewinding = seats[1].RedHeld >= RewindDelay || seats[2].RedHeld >= RewindDelay;
            if (seat.RedHeld >= RewindDelay && (seat.RedHeld - RewindDelay) % RewindEvery == 0) Undo();

            // Green: hold to restart.
            seat.GreenHeld = seat.Green && stats.Moves > 0 ? seat.GreenHeld + 1 : 0;
            if (seat.GreenHeld >= RestartHold)
            {
                seat.GreenHeld = 0;
                Restart();
                return;
            }
        }
        seat.PendingGreen = false;
        if (seat.PendingBlue)
        {
            seat.PendingBlue = false;
            if (mode == ShuntMode.Solo) RequestHint();
        }
        if (Busy(bot))
        {
            // Keep a fresh push for when the robot arrives.
            return;
        }
        var d = NextMove(seat);
        if (d >= 0) TryMove(bot, d);
    }

    public bool Rewinding { get; private set; }

    private void TryMove(int bot, int dir)
    {
        faces[bot] = dir;
        var before = room.Clone();
        var beforeStats = stats;
        var m = Rules.Apply(yard, room, bot, dir);
        if (m.Kind == MoveKind.NeedsPartner)
        {
            leans[bot] = (dir, m.Pallet, step);
            var other = 1 - bot;
            var (od, op, at) = leans[other];
            if (op == m.Pallet && od == dir && step - at <= LeanWindow)
            {
                var pair = Rules.ApplyPair(yard, room, dir);
                if (pair.Kind == MoveKind.PalletPush)
                {
                    faces[other] = dir;
                    leans[0] = leans[1] = (-1, -1, -1000);
                    Moved(before, beforeStats, pair);
                    return;
                }
            }
            LeanEffect(bot, dir);
            return;
        }
        if (m.Kind == MoveKind.Blocked)
        {
            BumpEffect(bot, dir);
            return;
        }
        Moved(before, beforeStats, m);
    }

    private void Moved(YardState before, Stats beforeStats, Move m)
    {
        if (mode != ShuntMode.Duel) history.Push((before, beforeStats));
        version++;
        hintPath = Array.Empty<int>();
        stuck = false;
        stats.Moves++;
        if (m.Kind != MoveKind.Walk) stats.Pushes++;
        var seated = m.Seated && !m.Unseated;
        if (seated)
        {
            stats.Combo = stats.Seats > 0 && stats.Moves - stats.LastSeatMove <= ComboWindow ? stats.Combo + 1 : 1;
            stats.BestCombo = Math.Max(stats.BestCombo, stats.Combo);
            stats.LastSeatMove = stats.Moves;
            stats.Seats++;
        }
        MoveEffect(m, seated);

        if (mode == ShuntMode.Duel)
        {
            if (m.Kind == MoveKind.Push) jammedSince.Remove(m.CrateId);
            for (var p = 1; p <= 2; p++)
            {
                var kind = p == 1 ? CrateKind.Orange : CrateKind.Blue;
                if (Rules.DuelSeated(yard, room, kind) == Rules.DuelSockets(yard, kind))
                {
                    EndRound(p);
                    return;
                }
            }
            return;
        }
        if (Rules.Solved(yard, room))
        {
            Solved();
            return;
        }
        if (mode == ShuntMode.Solo && m.Kind == MoveKind.Push) CheckStuck();
        if (mode == ShuntMode.Coop && CoopHopeless()) MarkStuck();
    }

    private void Undo()
    {
        if (history.Count == 0) return;
        var (s, st) = history.Pop();
        room = s;
        stats = st;
        undosUsed++;
        version++;
        hintPath = Array.Empty<int>();
        stuck = false;
        UndoEffect();
    }

    private void Restart()
    {
        if (stats.Moves == 0) return;
        room = yard.Start.Clone();
        stats = default;
        history.Clear();
        undosUsed++;
        version++;
        hintPath = Array.Empty<int>();
        stuck = false;
        RestartEffect();
    }

    // ---------- Hints and the stuck check ----------

    private Task<Solution> Work(Func<Solution> job) => Inline ? Task.FromResult(job()) : Task.Run(job);

    private void RequestHint()
    {
        if (hintTask != null || !Solver.CanSolve(yard, room)) return;
        var snapshot = room.Clone();
        var y = yard;
        hintVersion = version;
        hintTask = Work(() => Solver.Solve(y, snapshot, 400_000));
        PollWork();
    }

    private void CheckStuck()
    {
        var snapshot = room.Clone();
        var y = yard;
        stuckVersion = version;
        stuckTask = Work(() => Solver.Solve(y, snapshot, 30_000));
        PollWork();
    }

    private void PollWork()
    {
        if (hintTask is { IsCompleted: true })
        {
            var sol = hintTask.Result;
            hintTask = null;
            if (hintVersion == version)
            {
                if (sol.Status == SolveStatus.Solved && sol.MoveCount > 0)
                {
                    var path = new List<int>();
                    var s = room.Clone();
                    foreach (var d in sol.Moves)
                    {
                        var m = Rules.Apply(yard, s, 0, d);
                        path.Add(m.To);
                        if (m.Kind == MoveKind.Push)
                        {
                            path.Add(m.Path[1]);
                            break;
                        }
                    }
                    hintPath = path.ToArray();
                    hintAt = step;
                    if (!hinted && run == ShuntRun.NightRun) nightLeft = Math.Max(StepsPerSecond, nightLeft - NightHintSeconds * StepsPerSecond);
                    hinted = true;
                    HintEffect();
                }
                else if (sol.Status == SolveStatus.Unsolvable) MarkStuck();
            }
        }
        if (stuckTask is { IsCompleted: true })
        {
            var sol = stuckTask.Result;
            stuckTask = null;
            if (stuckVersion == version && sol.Status == SolveStatus.Unsolvable) MarkStuck();
        }
    }

    private void MarkStuck()
    {
        if (stuck) return;
        stuck = true;
        stuckAt = step;
        StuckEffect();
    }

    private bool CoopHopeless()
    {
        var plain = room.Crates.Count(c => c.Kind == CrateKind.Plain);
        var needed = yard.PlainSockets - room.Pallets.Count * 2;
        var jammed = room.Crates.Count(c => c.Kind == CrateKind.Plain && Rules.Cornered(yard, c));
        return plain - jammed < needed;
    }

    // ---------- Duel ----------

    private void DuelJams()
    {
        foreach (var c in room.Crates.ToList())
        {
            if (!Rules.Cornered(yard, c))
            {
                jammedSince.Remove(c.Id);
                continue;
            }
            if (!jammedSince.TryGetValue(c.Id, out var since))
            {
                jammedSince[c.Id] = step;
                continue;
            }
            if (step - since < RespawnSteps) continue;
            var home = yard.Start.Crates.First(s => s.Id == c.Id).Cell;
            var spot = FreeNear(home);
            if (spot < 0) continue;
            var i = room.CrateById(c.Id);
            var from = room.Crates[i].Cell;
            room.Crates[i] = c with { Cell = spot };
            jammedSince.Remove(c.Id);
            RespawnEffect(from, spot, c.Kind);
        }
    }

    /// <summary>The nearest free floor cell to <paramref name="cell"/> (itself if free), or -1.</summary>
    private int FreeNear(int cell)
    {
        var seen = new HashSet<int> { cell };
        var q = new Queue<int>();
        q.Enqueue(cell);
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            if (yard.Tiles[c] == Tile.Floor && room.CrateAt(c) < 0 && room.BotAt(c) < 0 && room.PalletAt(c) < 0 && yard.Sockets[c] == Bits.Socket.None)
                return c;
            for (var d = 0; d < 4; d++)
            {
                var n = yard.Step(c, d);
                if (n < 0 || yard.Solid(n) || !seen.Add(n)) continue;
                q.Enqueue(n);
            }
        }
        return -1;
    }

    private void EndRound(int winner)
    {
        roundWinner = winner;
        if (winner > 0) wins[winner]++;
        RoundEffect(winner);
        Enter(ShuntPhase.RoundOver);
    }

    public int RoundWinner => roundWinner;

    // ---------- Solved, the light show and the bonus ----------

    private void Solved()
    {
        Enter(ShuntPhase.Clear);
        hintPath = Array.Empty<int>();
        var seconds = (step - roomStartStep) / StepsPerSecond;
        tally.Clear();
        lastStars = 0;
        lastBonusSeconds = 0;
        var lit = yard.PlainSockets;
        tally.Add(("LIT", lit * 100));
        switch (mode)
        {
            case ShuntMode.Solo when run == ShuntRun.Shift:
            {
                var par = yard.Par;
                if (stats.Moves <= par) tally.Add(("PAR", 500));
                else if (stats.Moves * 2 <= par * 3) tally.Add(("NEAR PAR", 200));
                if (stats.BestCombo >= 2) tally.Add(($"COMBO X{stats.BestCombo}", stats.BestCombo * 150));
                if (!hinted) tally.Add(("NO HINT", 200));
                if (undosUsed == 0) tally.Add(("CLEAN", 300));
                var yardNo = roomIndex / Rooms.RoomsPerYard + 1;
                if (yardNo > 1) tally.Add(($"YARD X{yardNo}", tally.Sum(t => t.Value) * (yardNo - 1)));
                lastStars = stats.Moves <= par && !hinted ? 3 : stats.Moves * 2 <= par * 3 ? 2 : 1;
                if (hinted) lastStars = Math.Min(lastStars, 2);
                if (lastStars > stars[roomIndex])
                {
                    stars[roomIndex] = lastStars;
                    SaveStars();
                }
                power = YardPower(roomIndex / Rooms.RoomsPerYard);
                break;
            }
            case ShuntMode.Solo:
            {
                nightCleared++;
                tally.Add(("SPEED", Math.Max(0, 600 - seconds * 10)));
                if (stats.BestCombo >= 2) tally.Add(($"COMBO X{stats.BestCombo}", stats.BestCombo * 150));
                if (!hinted) tally.Add(("NO HINT", 200));
                var mult = 1 + nightCleared / 4;
                if (mult > 1) tally.Add(($"RUN X{mult}", tally.Sum(t => t.Value) * (mult - 1)));
                lastBonusSeconds = 15 + stats.Pushes / 2;
                nightLeft += lastBonusSeconds * StepsPerSecond;
                power = Math.Min(1, (nightCleared % 4) / 3f);
                // Start the next room now; it's needed once the bonus is counted.
                var cleared = nightCleared;
                nextNight = Inline
                    ? Task.FromResult(MakeNight(cleared, TimeSpan.FromMilliseconds(150)))
                    : Task.Run(() => MakeNight(cleared, TimeSpan.FromMilliseconds(150)));
                break;
            }
            case ShuntMode.Coop:
            {
                tally.Add(("PALLETS", room.Pallets.Count * 200));
                tally.Add(("SPEED", Math.Max(0, 900 - seconds * 8)));
                if (undosUsed == 0) tally.Add(("CLEAN", 300));
                if (roomIndex + 1 > coopReached && roomIndex + 1 < Rooms.Coop.Length)
                {
                    coopReached = roomIndex + 1;
                    SaveCoop();
                }
                power = (roomIndex % 3 + 1) / 3f;
                break;
            }
        }
        tallyTotal = tally.Sum(t => t.Value);
        tally.RemoveAll(t => t.Value == 0 && t.Label != "LIT");
        SolvedEffect();
    }

    private void EnterBonus()
    {
        Enter(ShuntPhase.Bonus);
        BonusCardEffect();
    }

    /// <summary>The steps it takes to count every line and the total.</summary>
    private int BonusCountSteps => (tally.Count + 1) * BonusLineSteps + 10;
    public bool BonusCounted => Phase == ShuntPhase.Bonus && PhaseSteps >= BonusCountSteps;

    private void BonusStep(int since)
    {
        var seat = seats[1];
        var lines = tally.Count;
        if (since <= lines * BonusLineSteps && since % BonusLineSteps == 1 && (since - 1) / BonusLineSteps < lines)
            Sfx.Play(Sfx.Coin, 0.6f, 1 + (since - 1) / BonusLineSteps * 0.08f);
        if (since == lines * BonusLineSteps + 1)
        {
            score += tallyTotal;
            Sfx.Play(Sfx.Score);
        }
        if (lastStars > 0)
        {
            var starStep = lines * BonusLineSteps + 6;
            for (var i = 0; i < lastStars; i++)
                if (since == starStep + i * 5) Sfx.Play(Sfx.Pickup, 0.8f, 1 + i * 0.25f);
        }
        if (seat.PendingGreen && since < BonusCountSteps)
        {
            // Green skips the count straight to the end.
            if (since <= lines * BonusLineSteps) score += tallyTotal;
            phaseAt = step - BonusCountSteps;
            since = BonusCountSteps;
            seat.PendingGreen = false;
        }
        if (since >= BonusCountSteps && (seat.PendingGreen || since >= BonusCountSteps + BonusHoldSteps)) NextRoom();
        ClearPresses();
    }

    private void NextRoom()
    {
        switch (mode)
        {
            case ShuntMode.Solo when run == ShuntRun.Shift:
                if (roomIndex % Rooms.RoomsPerYard == Rooms.RoomsPerYard - 1 || roomIndex == Rooms.Shift.Length - 1)
                {
                    var yardNo = roomIndex / Rooms.RoomsPerYard;
                    var yardStars = Enumerable.Range(yardNo * Rooms.RoomsPerYard, Rooms.RoomsPerYard).Sum(i => stars[i]);
                    score += yardStars * 1000;
                    Enter(ShuntPhase.Jackpot);
                    JackpotEffect();
                    return;
                }
                roomIndex++;
                SetRoom(Rooms.Shift[roomIndex], (Theme)(roomIndex / Rooms.RoomsPerYard));
                BeginRoom();
                return;
            case ShuntMode.Solo:
            {
                var made = nextNight?.Result ?? MakeNight(nightCleared, TimeSpan.FromMilliseconds(150));
                nextNight = null;
                var t = (Theme)(nightCleared / 3 % 4);
                if (made!.Yard.Dark) t = Theme.NightYard;
                SetRoom(made.Yard, t);
                if (nightCleared % 3 == 0)
                {
                    power = 0;
                    Enter(ShuntPhase.Card);
                    CardEffect();
                }
                else BeginRoom();
                return;
            }
            case ShuntMode.Coop:
                if (roomIndex == Rooms.Coop.Length - 1)
                {
                    score += 5000;
                    Enter(ShuntPhase.Jackpot);
                    JackpotEffect();
                    return;
                }
                roomIndex++;
                SetRoom(Rooms.Coop[roomIndex], CoopTheme(roomIndex));
                if (roomIndex % 3 == 0)
                {
                    power = 0;
                    Enter(ShuntPhase.Card);
                    CardEffect();
                }
                else BeginRoom();
                return;
        }
    }
}
