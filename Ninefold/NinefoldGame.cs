using System.Diagnostics;
using Core;
using Core.Scores;
using Core.Sounds;

namespace Ninefold;

public enum NinefoldMode
{
    /// <summary>One player against a draining clock, board after board.</summary>
    Rush,
    /// <summary>One player, endless: place the digit you're handed; full rows, columns and boxes clear.</summary>
    Drop,
    /// <summary>Two players on one board at once: each correct digit claims its cell.</summary>
    Claim,
}

public enum NinefoldPhase
{
    Play,
    Interlude,   // Rush: between boards.
    Over,        // The final card, then the game reports its result.
}

/// <summary>
/// Ninefold: an arcade Sudoku for the 64x64 panel. Nine 6-pixel cells and ten 1-pixel lines make
/// exactly 64, and the panel's outer ring of 252 LEDs is the clock, the fuse or the score bar.
///
///   Stick moves the cursor. Hold Green and the stick becomes a keypad laid out like a phone's
///   (centre 5, up-left 1); let go to place the digit. Red turns notes on and off (Rush).
///   Blue is a hint for 15 seconds (Rush). Yellow is the arcade's pause. In Drop, Green drops the
///   digit you're holding.
///
/// RUSH: correct digits score 10 x combo and add 3 s; another within 4 s raises the combo (to x5,
/// which sets off 8 s of FEVER at double score). A wrong digit costs 10 s. Finishing a row, column
/// or box scores 50 and adds 5 s; the ninth of a digit scores 30. A solved board banks the time
/// left, and the next has fewer givens.
/// DROP: digits come from a shuffled bag. Place each where it's allowed; a row, column or box
/// holding all nine clears. If the fuse burns out a stone falls; a clear next to a stone breaks it.
/// The game ends when no cell is empty.
/// CLAIM: a correct digit claims the cell (+1); a wrong one locks you out for 3 s. When a unit fills,
/// whoever placed most of it takes +3. Most points when the board is solved wins.
///
/// Runs in fixed 30-per-second steps timed by a clock.
/// </summary>
public sealed partial class NinefoldGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;
    private const float Dt = 1f / StepsPerSecond;

    public const float RushStartSeconds = 120;
    public const float RushMaxSeconds = 180;
    public const int FirstGivens = 40;
    public const int FewestGivens = 26;
    public const int ClaimGivens = 36;
    public const float ComboWindow = 4;
    public const float FeverSeconds = 8;
    public const float WrongSeconds = 10;
    public const float HintSeconds = 15;
    public const float LockSeconds = 3;
    public const float InterludeSeconds = 3.2f;
    public const float DropFirstFuse = 7;
    public const float DropFastestFuse = 2.5f;
    public const float ClearSeconds = 0.45f;
    private const int DropSeeds = 18;
    private const int RepeatDelay = 8;
    private const int RepeatEvery = 3;
    private const int OverSteps = 110;

    private readonly NinefoldMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { null!, new(), new() };

    private readonly int[] g = new int[Sudoku.Cells];
    private int[] sol = new int[Sudoku.Cells];
    private readonly bool[] given = new bool[Sudoku.Cells];
    private readonly int[] owner = new int[Sudoku.Cells];       // 1, 2 or 3 for a hint
    private readonly int[] notes = new int[Sudoku.Cells];
    private readonly float[] appear = new float[Sudoku.Cells];   // when each digit pops in
    private readonly bool[] stone = new bool[Sudoku.Cells];
    private readonly bool[] seeded = new bool[Sudoku.Cells];     // Drop's starting digits
    private readonly int[] won = new int[27];

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int phaseAt;
    private GameOverState result = GameOverState.EndOfGame;

    // Rush
    private int score;
    private int combo = 1;
    private float lastPlaceAt = -100;
    private float clock = RushStartSeconds;
    private int board = 1;
    private float fever;
    private float interlude;
    private bool blank;
    private (int[] Puzzle, int[] Solution)? nextBoard;
    private int hintsUsed, mistakes, fevers;

    // Drop
    private readonly List<int> bag = new();
    private int hold;
    private float fuse = DropFirstFuse, fuseMax = DropFirstFuse;
    private int clears, level = 1;
    private (int[] Units, float T, int From)? clearing;
    private int stonesDropped;

    // Claim
    private readonly int[] claimScore = new int[3];
    private readonly float[] locked = new float[3];
    private int lead;

    private sealed class Seat
    {
        public int X = 4, Y = 4;
        public int HeldDx, HeldDy, HeldSteps;
        public int PendingDx, PendingDy;
        public bool Green, Red, Blue;
        public bool GreenWas = true, RedWas = true, BlueWas = true;
        public bool PendingGreen, PendingRed, PendingBlue;
        public bool Keypad;
        public int Sel = 5;
        public int PendingPlace;
        public bool Notes;
        public (bool, bool, bool, bool)? LightShown;
        public int LightWrittenAt = int.MinValue;
    }

    public NinefoldGame(NinefoldMode mode = NinefoldMode.Rush, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        switch (mode)
        {
            case NinefoldMode.Rush:
                LoadBoard(Sudoku.Make(FirstGivens, this.random));
                break;
            case NinefoldMode.Claim:
                LoadBoard(Sudoku.Make(ClaimGivens, this.random));
                break;
            case NinefoldMode.Drop:
                var full = new int[Sudoku.Cells];
                Sudoku.Fill(full, this.random);
                var cells = Enumerable.Range(0, Sudoku.Cells).ToArray();
                Sudoku.Shuffle(cells, this.random);
                foreach (var c in cells.Take(DropSeeds))
                {
                    g[c] = full[c];
                    seeded[c] = true;
                }
                Wave();
                NextDigit();
                break;
        }
        // In Claim, player 2 sits across the box: their cursor starts on their side of the middle.
        if (mode == NinefoldMode.Claim) (seats[1].Y, seats[2].Y) = (5, 3);
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // ---------- Read-only views, for tests and tools ----------

    public NinefoldMode Mode => mode;
    public NinefoldPhase Phase { get; private set; } = NinefoldPhase.Play;
    public int Steps => step;
    public IReadOnlyList<int> Grid => g;
    public IReadOnlyList<int> Solution => sol;
    public bool IsGiven(int cell) => given[cell];
    public bool IsStone(int cell) => stone[cell];
    public int Owner(int cell) => owner[cell];
    public int NotesAt(int cell) => notes[cell];
    public (int X, int Y) Cursor(int player) => (seats[player].X, seats[player].Y);
    public bool KeypadOpen(int player) => seats[player].Keypad;
    public int KeypadDigit(int player) => seats[player].Sel;
    public bool NotesOn => seats[1].Notes;
    /// <summary>True when the player sits across the box and steers the other way round.</summary>
    public bool Inverted(int player) => mode == NinefoldMode.Claim && player == 2;
    public int Score => mode == NinefoldMode.Claim ? claimScore[1] : score;
    public int ClaimScore(int player) => claimScore[player];
    public float Locked(int player) => locked[player];
    public int Combo => combo;
    public float Fever => fever;
    public int Fevers => fevers;
    public float Clock => clock;
    public int Board => board;
    public int HintsUsed => hintsUsed;
    public int Mistakes => mistakes;
    public int Hold => hold;
    public float Fuse => fuse;
    public int Level => level;
    public int Clears => clears;
    public int StonesDropped => stonesDropped;
    public bool Clearing => clearing != null;
    public double Brightness => panel.LastBrightness;

    public bool CanAct(int player) => Phase == NinefoldPhase.Play && (player == 1 || mode == NinefoldMode.Claim);

    // ---------- High scores ----------

    public string HighScoreKey => mode switch
    {
        NinefoldMode.Drop => "ninefold-drop",
        NinefoldMode.Claim => "ninefold-claim",
        _ => "ninefold-rush",
    };

    public string HighScoreTitle => mode == NinefoldMode.Drop ? "NINEFOLD DROP" : "NINEFOLD RUSH";
    public int FinalScore => mode == NinefoldMode.Claim ? 0 : score;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode == NinefoldMode.Claim) PlayerInput(2, console);
    }

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        if (CanAct(player))
        {
            var stick = console.ReadJoystick();
            var buttons = console.ReadButtons();
            seat.Green = buttons.IsGreenPushed();
            seat.Red = buttons.IsRedPushed();
            seat.Blue = buttons.IsBluePushed();
            var keypadMode = mode != NinefoldMode.Drop;
            if (keypadMode && seat.Keypad)
            {
                // The keypad reads the stick from where the player sits, so it needs no turning round.
                int kx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
                int ky = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
                seat.Sel = (ky + 1) * 3 + kx + 2;
                if (!seat.Green)
                {
                    seat.Keypad = false;
                    seat.PendingPlace = seat.Sel;
                }
                seat.HeldDx = seat.HeldDy = seat.PendingDx = seat.PendingDy = 0;
            }
            else
            {
                var (dx, dy) = Direction(stick, seat);
                if (Inverted(player)) (dx, dy) = (-dx, -dy);
                if ((dx, dy) != (0, 0) && (dx, dy) != (seat.HeldDx, seat.HeldDy)) (seat.PendingDx, seat.PendingDy) = (dx, dy);
                (seat.HeldDx, seat.HeldDy) = (dx, dy);
                if (seat.Green && !seat.GreenWas)
                {
                    if (keypadMode && locked[player] <= 0)
                    {
                        seat.Keypad = true;
                        seat.Sel = 5;
                    }
                    else seat.PendingGreen = true;
                }
            }
            if (seat.Red && !seat.RedWas) seat.PendingRed = true;
            if (seat.Blue && !seat.BlueWas) seat.PendingBlue = true;
            seat.GreenWas = seat.Green;
            seat.RedWas = seat.Red;
            seat.BlueWas = seat.Blue;
        }
        else
        {
            // A press has to start while you can act: one held through a change of phase doesn't count.
            seat.HeldDx = seat.HeldDy = seat.PendingDx = seat.PendingDy = 0;
            seat.Green = seat.Red = seat.Blue = false;
            seat.PendingGreen = seat.PendingRed = seat.PendingBlue = false;
            seat.GreenWas = seat.RedWas = seat.BlueWas = true;
            seat.Keypad = false;
            seat.PendingPlace = 0;
        }

        // Lights show what each button does now. Written only when they change, or every half second.
        var lights = Lights(player);
        if (lights == seat.LightShown && step - seat.LightWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(lights.Red, lights.Green, lights.Blue, lights.Yellow);
        seat.LightShown = lights;
        seat.LightWrittenAt = step;
    }

    // One direction at a time: on a diagonal keep whichever half of it was already held, else go sideways.
    private static (int, int) Direction(JoystickDirection stick, Seat seat)
    {
        int dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        int dy = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        if (dx != 0 && dy != 0)
        {
            if (seat.HeldDy == dy && seat.HeldDx == 0) return (0, dy);
            return (dx, 0);
        }
        return (dx, dy);
    }

    private (bool Red, bool Green, bool Blue, bool Yellow) Lights(int player)
    {
        if (!CanAct(player)) return (false, false, false, false);
        return mode switch
        {
            NinefoldMode.Rush => (true, true, Sudoku.Single(g) != null, false),
            NinefoldMode.Drop => (false, clearing == null, false, false),
            _ => (false, locked[player] <= 0, false, false),
        };
    }

    private static (int Dx, int Dy) NextMove(Seat seat)
    {
        if ((seat.PendingDx, seat.PendingDy) != (0, 0))
        {
            var move = (seat.PendingDx, seat.PendingDy);
            seat.PendingDx = seat.PendingDy = 0;
            seat.HeldSteps = 0;
            return move;
        }
        if ((seat.HeldDx, seat.HeldDy) == (0, 0))
        {
            seat.HeldSteps = 0;
            return (0, 0);
        }
        seat.HeldSteps++;
        return seat.HeldSteps >= RepeatDelay && (seat.HeldSteps - RepeatDelay) % RepeatEvery == 0 ? (seat.HeldDx, seat.HeldDy) : (0, 0);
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
    }

    private float Now => step * Dt;

    private void Step()
    {
        step++;
        UpdateEffects();
        switch (Phase)
        {
            case NinefoldPhase.Play:
                for (var p = 1; p <= (mode == NinefoldMode.Claim ? 2 : 1); p++)
                    if (Phase == NinefoldPhase.Play) SeatStep(p);
                if (Phase == NinefoldPhase.Play) ModeStep();
                break;
            case NinefoldPhase.Interlude:
                InterludeFireworks();
                interlude -= Dt;
                if (interlude <= 0) NextRushBoard();
                break;
            case NinefoldPhase.Over:
                if (step - phaseAt >= OverSteps) State = result;
                break;
        }
    }

    private void Enter(NinefoldPhase phase)
    {
        Phase = phase;
        phaseAt = step;
        foreach (var s in seats.Skip(1)) s.Keypad = false;
    }

    private void ModeStep()
    {
        switch (mode)
        {
            case NinefoldMode.Rush:
                if (fever > 0) fever = Math.Max(0, fever - Dt);
                var before = clock;
                clock -= Dt;
                if (clock > 0 && clock < 10 && (int)before != (int)clock) Sfx.Play((int)clock % 2 == 0 ? Sfx.TickTock : Sfx.Tock);
                if (clock <= 0)
                {
                    clock = 0;
                    GameOverShake();
                    result = GameOverState.EndOfGame;
                    Enter(NinefoldPhase.Over);
                }
                break;
            case NinefoldMode.Drop:
                if (clearing is { } c)
                {
                    clearing = c with { T = c.T + Dt };
                    if (c.T + Dt >= ClearSeconds) FinishClear();
                }
                else
                {
                    fuse -= Dt;
                    if (fuse <= 0) DropStone();
                }
                break;
            case NinefoldMode.Claim:
                for (var p = 1; p <= 2; p++) locked[p] = Math.Max(0, locked[p] - Dt);
                break;
        }
    }

    private void SeatStep(int p)
    {
        var seat = seats[p];
        if (seat.PendingPlace != 0)
        {
            var d = seat.PendingPlace;
            seat.PendingPlace = 0;
            Place(p, seat.Y * 9 + seat.X, d);
        }
        if (seat.PendingGreen)
        {
            seat.PendingGreen = false;
            if (mode == NinefoldMode.Drop) PlaceDrop(seat.Y * 9 + seat.X);
        }
        if (seat.PendingRed)
        {
            seat.PendingRed = false;
            if (mode == NinefoldMode.Rush)
            {
                seat.Notes = !seat.Notes;
                Sfx.Play(Sfx.Click);
            }
        }
        if (seat.PendingBlue)
        {
            seat.PendingBlue = false;
            if (mode == NinefoldMode.Rush) Hint();
        }
        if (Phase != NinefoldPhase.Play || seat.Keypad) return;
        var (dx, dy) = NextMove(seat);
        if ((dx, dy) == (0, 0)) return;
        // The cursor wraps round the board's edges.
        MoveCursor(p, (seat.X + dx + 9) % 9, (seat.Y + dy + 9) % 9);
    }

    private void Place(int p, int cell, int digit)
    {
        if (mode == NinefoldMode.Rush) PlaceRush(cell, digit);
        else if (mode == NinefoldMode.Claim) PlaceClaim(p, cell, digit);
    }

    private void LoadBoard((int[] Puzzle, int[] Solution) b)
    {
        Array.Copy(b.Puzzle, g, Sudoku.Cells);
        sol = b.Solution;
        for (var i = 0; i < Sudoku.Cells; i++)
        {
            given[i] = g[i] != 0;
            owner[i] = 0;
            notes[i] = 0;
        }
        Wave();
    }

    /// <summary>The digits on the board pop in from the centre outwards.</summary>
    private void Wave()
    {
        for (var i = 0; i < Sudoku.Cells; i++)
            appear[i] = Now + MathF.Sqrt(MathF.Pow(Sudoku.Row(i) - 4, 2) + MathF.Pow(Sudoku.Col(i) - 4, 2)) * 0.045f;
    }

    private IEnumerable<int> UnitsDone(int cell) => Sudoku.CellUnits[cell].Where(u => Sudoku.Complete(g, u));

    private void ClearNotes(int cell, int digit)
    {
        notes[cell] = 0;
        foreach (var p in Sudoku.Peers[cell]) notes[p] &= ~(1 << digit);
    }

    // ---------- Rush ----------

    private void PlaceRush(int cell, int digit)
    {
        if (given[cell] || g[cell] != 0) return;
        if (seats[1].Notes)
        {
            notes[cell] ^= 1 << digit;
            return;
        }
        if (sol[cell] != digit)
        {
            mistakes++;
            clock = Math.Max(0, clock - WrongSeconds);
            combo = 1;
            fever = 0;
            WrongEffect(cell, digit);
            FloatText("-10", cell, Bad);
            return;
        }
        g[cell] = digit;
        owner[cell] = 1;
        ClearNotes(cell, digit);
        combo = Now - lastPlaceAt < ComboWindow ? Math.Min(5, combo + 1) : 1;
        lastPlaceAt = Now;
        score += 10 * combo * (fever > 0 ? 2 : 1);
        clock = Math.Min(RushMaxSeconds, clock + 3);
        PlacedEffect(cell, DigitColor(digit), 6 + combo * 4, 16 + combo * 5);
        if (combo >= 2) FloatText("X" + combo, cell, ComboColors[combo - 1]);
        if (combo == 5 && fever <= 0)
        {
            fever = FeverSeconds;
            fevers++;
            FeverEffect();
        }
        foreach (var u in UnitsDone(cell))
        {
            score += 50;
            clock = Math.Min(RushMaxSeconds, clock + 5);
            UnitEffect(u, cell, DigitColor(digit));
        }
        if (g.Count(v => v == digit) == 9)
        {
            score += 30;
            DigitDoneEffect(digit);
        }
        if (g.All(v => v != 0)) RushSolved(cell);
    }

    private void Hint()
    {
        if (Sudoku.Single(g) is not { } h) return;
        hintsUsed++;
        clock = Math.Max(1, clock - HintSeconds);
        combo = 1;
        g[h.Cell] = h.Digit;
        owner[h.Cell] = 3;
        ClearNotes(h.Cell, h.Digit);
        HintEffect(h.Unit, h.Cell);
        FloatText("-15", h.Cell, HintColor);
        if (g.All(v => v != 0)) RushSolved(h.Cell);
    }

    private void RushSolved(int cell)
    {
        score += (int)MathF.Round(clock) * 5;
        SolvedEffect(cell);
        blank = true;
        interlude = InterludeSeconds;
        nextBoard = Sudoku.Make(Math.Max(FewestGivens, FirstGivens - 3 * board), random);
        Enter(NinefoldPhase.Interlude);
    }

    private void NextRushBoard()
    {
        board++;
        LoadBoard(nextBoard ?? Sudoku.Make(FewestGivens, random));
        nextBoard = null;
        blank = false;
        clock = Math.Min(RushMaxSeconds, clock + 60);
        combo = 1;
        Enter(NinefoldPhase.Play);
    }

    // ---------- Claim ----------

    private void PlaceClaim(int p, int cell, int digit)
    {
        if (given[cell] || g[cell] != 0 || locked[p] > 0) return;
        if (sol[cell] != digit)
        {
            locked[p] = LockSeconds;
            WrongEffect(cell, digit);
            return;
        }
        g[cell] = digit;
        owner[cell] = p;
        claimScore[p]++;
        ClearNotes(cell, digit);
        PlacedEffect(cell, PlayerColor(p), 10, 22);
        foreach (var u in UnitsDone(cell))
        {
            int a = 0, b = 0;
            foreach (var c in Sudoku.Units[u])
                if (owner[c] == 1) a++;
                else if (owner[c] == 2) b++;
            var w = a > b ? 1 : b > a ? 2 : 0;
            if (w > 0)
            {
                claimScore[w] += 3;
                won[u] = w;
                FloatText("+3", cell, PlayerColor(w));
            }
            UnitEffect(u, cell, w > 0 ? PlayerColor(w) : Rgb.White);
        }
        var leader = claimScore[1] > claimScore[2] ? 1 : claimScore[2] > claimScore[1] ? 2 : 0;
        if (leader != 0 && leader != lead)
        {
            lead = leader;
            LeadEffect(leader);
        }
        if (g.All(v => v != 0))
        {
            result = claimScore[1] > claimScore[2] ? GameOverState.Player1Wins
                : claimScore[2] > claimScore[1] ? GameOverState.Player2Wins : GameOverState.Draw;
            ClaimOverEffect(cell);
            Enter(NinefoldPhase.Over);
        }
    }

    // ---------- Drop ----------

    private void NextDigit()
    {
        if (bag.Count == 0)
        {
            var b = Enumerable.Range(1, 9).ToArray();
            Sudoku.Shuffle(b, random);
            bag.AddRange(b);
        }
        hold = bag[^1];
        bag.RemoveAt(bag.Count - 1);
        fuse = fuseMax;
    }

    /// <summary>True if the digit may go in the cell: it's empty, not a stone, and nothing it sees holds the digit.</summary>
    public bool Legal(int cell, int digit) => g[cell] == 0 && !stone[cell] && Sudoku.Allowed(g, cell, digit);

    private void PlaceDrop(int cell)
    {
        if (clearing != null) return;
        if (!Legal(cell, hold))
        {
            WrongEffect(cell, hold);
            return;
        }
        g[cell] = hold;
        seeded[cell] = false;
        PlacedEffect(cell, DigitColor(hold), 10, 20);
        var units = UnitsDone(cell).Where(u => !Sudoku.Units[u].Any(c => stone[c])).ToArray();
        if (units.Length > 0)
        {
            clearing = (units, 0, cell);
            foreach (var u in units) UnitEffect(u, cell, Lime);
        }
        NextDigit();
        if (clearing == null) CheckDropEnd();
    }

    private void FinishClear()
    {
        var (units, _, from) = clearing!.Value;
        clearing = null;
        var cells = units.SelectMany(u => Sudoku.Units[u]).Distinct().ToList();
        foreach (var c in cells) Shatter(c, from, 70);
        foreach (var c in cells)
        {
            g[c] = 0;
            seeded[c] = false;
        }
        foreach (var c in cells)
        {
            int r = Sudoku.Row(c), col = Sudoku.Col(c);
            foreach (var (a, b) in new[] { (0, 1), (0, -1), (1, 0), (-1, 0) })
            {
                int rr = r + a, cc = col + b;
                if (rr is < 0 or > 8 || cc is < 0 or > 8 || !stone[rr * 9 + cc]) continue;
                stone[rr * 9 + cc] = false;
                StoneBreakEffect(rr * 9 + cc);
            }
        }
        var points = 100 * units.Length * units.Length * level;
        var oldLevel = level;
        score += points;
        clears += units.Length;
        level = 1 + clears / 5;
        fuseMax = Math.Max(DropFastestFuse, DropFirstFuse - 0.45f * (level - 1));
        fuse = Math.Min(fuse, fuseMax);
        FloatText("+" + points, from, Lime);
        if (units.Length > 1) Banner("X" + units.Length);
        else if (level > oldLevel) Banner("LEVEL " + level);
        CheckDropEnd();
    }

    private void DropStone()
    {
        var empty = Enumerable.Range(0, Sudoku.Cells).Where(c => g[c] == 0 && !stone[c]).ToArray();
        if (empty.Length == 0)
        {
            CheckDropEnd();
            return;
        }
        var cell = empty[random.Next(empty.Length)];
        stone[cell] = true;
        stonesDropped++;
        StoneEffect(cell);
        NextDigit();
        CheckDropEnd();
    }

    private void CheckDropEnd()
    {
        for (var c = 0; c < Sudoku.Cells; c++)
            if (g[c] == 0 && !stone[c]) return;
        result = GameOverState.EndOfGame;
        GameOverShake();
        Enter(NinefoldPhase.Over);
    }
}
