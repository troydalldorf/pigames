using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Sounds;

namespace Runback;

public enum RunbackMode
{
    /// <summary>Two players, facing each other across the box.</summary>
    Versus,
    /// <summary>Player 1 against the computer, whose news line faces player 1.</summary>
    VsComputer,
}

public enum RunbackPhase { Intro, Opening, Rolling, Move, NoMoves, GameEnd, MatchOver }

/// <summary>
/// Runback: backgammon to 3 points, quick. Full rules (bar, hits, blocks, doubles, bearing off,
/// gammons and backgammons; no doubling cube) with three changes for the cabinet:
///   - The dice roll themselves, and the stick only ever offers legal moves: Left and Right step
///     through them (source to destination lit on the board), Green or Red plays the one shown.
///     The first one offered is the computer's pick for you, so pressing Green again and again plays
///     a sensible turn.
///   - A shot clock: 8 seconds a turn (12 for doubles). When it runs out the computer plays the rest
///     of your turn for you.
///   - A hot point glows gold each turn. Land a checker on it and you bank a re-roll: next turn,
///     before your first move, Blue re-rolls your lower die.
///
/// Player 1 (ivory) sits at the near end and bears off bottom right; player 2 (red) at the far end,
/// bearing off top right. The left edge shows match points and banked re-rolls.
///
/// Runs in fixed 30-per-second steps timed by a clock, like Tic Tac Toe and Boomtown.
/// </summary>
public partial class RunbackGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;
    public const int MatchPoints = 3;

    private const int IntroSteps = 75;
    private const int TumbleSteps = 14;
    private const int FlightSteps = 9;
    private const int ClockSteps = 8 * StepsPerSecond;
    private const int DoublesClockSteps = 12 * StepsPerSecond;
    private const int AutoEvery = 8;
    private const int RepeatDelay = 8;
    private const int RepeatEvery = 4;
    private const int GameEndSteps = 120;
    private const int MatchOverSteps = 180;

    private readonly RunbackMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly BgAi ai;
    private readonly Seat[] seats = { null!, new(), new() };

    private readonly Particles particles = new(gravity: 0.03f);
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly List<Ring> rings = new();

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int phaseAt;

    private readonly int[] score = new int[3];
    private readonly int[] dice = { 1, 1 };
    private readonly int[] openingDice = { 1, 1 };
    private List<int> left = new();
    private List<BgMove> legal = new();
    private List<BgMove> plan = new();
    private int selected;
    private int movesThisTurn;
    private int clockLeft;
    private int clockFull;
    private bool autoPlay;
    private int nextAutoAt;
    private int rerollDie = -1;            // While a re-roll tumbles: which die.
    private readonly bool[] banked = new bool[3];
    private bool rerollReady;
    private int endAt;
    private int lastWinner;
    private int lastPoints;

    // Checkers in flight: drawn moving, and hidden from the stack they're heading for until they land.
    private readonly List<Flight> flights = new();
    private readonly Dictionary<(int Player, int Point), int> incoming = new();
    private readonly Dictionary<(int Player, int Point), int> leaving = new();

    private sealed class Flight
    {
        public int Player;
        public float FromX, FromY, ToX, ToY;
        public int Start, Length;
        public (int, int) Key;
        public Action? OnLand;
        public float Lift;
    }

    private sealed class Seat
    {
        public bool GreenWas = true, RedWas = true, BlueWas = true;
        public bool Play, Reroll;
        public int Dx, HeldDx, HeldSteps;
        public string Text = "";
        public Color TextColor = Color.White;
        public int TextUntil;
        public (bool G, bool B)? LightShown;
        public int LightWrittenAt = int.MinValue;
    }

    public RunbackGame(RunbackMode mode = RunbackMode.Versus, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        ai = new BgAi(new Random(this.random.Next()));
        Board = new BgBoard();
        Phase = RunbackPhase.Intro;
        Active = 1;
        HotPoint = 0;
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // Read-only views, for tests and tools.
    public BgBoard Board { get; private set; }
    public RunbackPhase Phase { get; private set; }
    public int Active { get; private set; }
    public int Steps => step;
    public int Score(int player) => score[player];
    public int Games { get; private set; }
    /// <summary>Turns begun, counting each game's first.</summary>
    public int Turns { get; private set; }
    public int MovesPlayed { get; private set; }
    public int Hits { get; private set; }
    public int AutoMoves { get; private set; }
    public int Rerolls { get; private set; }
    public int HotLandings { get; private set; }
    /// <summary>The glowing point, in player 1's numbering (0 when none).</summary>
    public int HotPoint { get; private set; }
    public IReadOnlyList<BgMove> Legal => legal;
    public BgMove? Selected => CanAct(Active) && legal.Count > 0 ? legal[selected] : null;
    public IReadOnlyList<int> DiceLeft => left;
    public bool RerollReady => rerollReady;
    public bool IsComputer(int player) => mode == RunbackMode.VsComputer && player == 2;
    public bool CanAct(int player) => Phase == RunbackPhase.Move && Active == player && !IsComputer(player) && !autoPlay &&
                                      flights.Count == 0 && legal.Count > 0;
    public bool CanReroll(int player) => CanAct(player) && rerollReady && movesThisTurn == 0;

    /// <summary>A player's own point as player 1 numbers it (how the board is laid out).</summary>
    public static int ScreenPoint(int player, int point) => player == 1 ? point : 25 - point;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    // Player 2 sits at the far end; their stick is turned round so Left and Right match what they see.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (!IsComputer(2)) PlayerInput(2, new PlayerConsoleInversionDecorator(console));
    }

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        var act = CanAct(player);
        if (act)
        {
            var stick = console.ReadJoystick();
            var buttons = console.ReadButtons();
            seat.Dx = (stick.IsRight() ? 1 : 0) - (stick.IsLeft() ? 1 : 0);
            var green = buttons.IsGreenPushed();
            var red = buttons.IsRedPushed();
            var blue = buttons.IsBluePushed();
            if (green && !seat.GreenWas || red && !seat.RedWas) seat.Play = true;
            if (blue && !seat.BlueWas) seat.Reroll = true;
            seat.GreenWas = green;
            seat.RedWas = red;
            seat.BlueWas = blue;
        }
        else
        {
            seat.Dx = 0;
            seat.GreenWas = seat.RedWas = seat.BlueWas = true;   // A press has to start on your turn.
        }

        var lights = (G: act, B: CanReroll(player));
        if (lights == seat.LightShown && step - seat.LightWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: false, green: lights.G, blue: lights.B, yellow: false);
        seat.LightShown = lights;
        seat.LightWrittenAt = step;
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
        for (var i = 0; i < Math.Min(steps, 3); i++) Step();
    }

    private void Step()
    {
        step++;
        if (hitStop.Consume()) return;
        flash.Update();
        particles.Update();
        shake.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        StepFlights();

        switch (Phase)
        {
            case RunbackPhase.Intro:
                if (step - phaseAt >= IntroSteps) StartOpening();
                break;
            case RunbackPhase.Opening:
                OpeningStep();
                break;
            case RunbackPhase.Rolling:
                if ((step - phaseAt) % 2 == 0)
                {
                    if (rerollDie < 0) { shownDice[0] = 1 + random.Next(6); shownDice[1] = 1 + random.Next(6); }
                    else shownDice[rerollDie] = 1 + random.Next(6);
                }
                if (step - phaseAt >= TumbleSteps) DiceLand();
                break;
            case RunbackPhase.Move:
                MoveStep();
                break;
            case RunbackPhase.NoMoves:
                if (step - phaseAt >= 36) EndTurn();
                break;
            case RunbackPhase.GameEnd:
                if (step - phaseAt == 30) ShowResult();
                if (step - phaseAt >= GameEndSteps) AfterGame();
                break;
            case RunbackPhase.MatchOver:
                if (step - phaseAt < MatchOverSteps - 30 && step % 8 == 0) Firework();
                if (step - phaseAt >= MatchOverSteps && State == GameOverState.None)
                    State = lastWinner == 1 ? GameOverState.Player1Wins : GameOverState.Player2Wins;
                break;
        }
        seats[1].Play = seats[2].Play = seats[1].Reroll = seats[2].Reroll = false;
    }

    private readonly int[] shownDice = { 1, 1 };

    private void SetPhase(RunbackPhase phase)
    {
        Phase = phase;
        phaseAt = step;
    }

    // ---------- Opening roll ----------

    private void StartOpening()
    {
        SetPhase(RunbackPhase.Opening);
        Sfx.Play(RunbackSounds.Dice);
        openingDice[0] = 1 + random.Next(6);
        openingDice[1] = 1 + random.Next(6);
        Say(1, Games == 0 ? "FIRST TO 3" : $"GAME {Games + 1}", Gold, 40);
        Say(2, Games == 0 ? "FIRST TO 3" : $"GAME {Games + 1}", Gold, 40);
    }

    private void OpeningStep()
    {
        var t = step - phaseAt;
        if (t < 24 && t % 2 == 0)
        {
            shownDice[0] = 1 + random.Next(6);
            shownDice[1] = 1 + random.Next(6);
        }
        if (t == 24)
        {
            shownDice[0] = openingDice[0];
            shownDice[1] = openingDice[1];
            Sfx.Play(Sfx.Click);
            rings.Add(new Ring(DieCentre(1, 0).X, DieCentre(1, 0).Y, 1.2f, 8) { Color = PlayerColor(1), AltColor = Dim(PlayerColor(1), 0.4f) });
            rings.Add(new Ring(DieCentre(2, 0).X, DieCentre(2, 0).Y, 1.2f, 8) { Color = PlayerColor(2), AltColor = Dim(PlayerColor(2), 0.4f) });
            if (openingDice[0] == openingDice[1])
            {
                Say(1, "TIE: AGAIN", Color.White, 30);
                Say(2, "TIE: AGAIN", Color.White, 30);
            }
            else
            {
                var first = openingDice[0] > openingDice[1] ? 1 : 2;
                Say(first, IsComputer(first) ? "CPU STARTS" : "YOU START", PlayerColor(first), 40);
                Say(BgBoard.Rival(first), IsComputer(first) ? "CPU STARTS" : "RIVAL STARTS", Grey, 40);
            }
        }
        if (t < 60) return;
        if (openingDice[0] == openingDice[1])
        {
            StartOpening();
            return;
        }
        Active = openingDice[0] > openingDice[1] ? 1 : 2;
        dice[0] = Math.Max(openingDice[0], openingDice[1]);
        dice[1] = Math.Min(openingDice[0], openingDice[1]);
        PickHotPoint();
        rerollReady = false;
        Turns++;
        BeginMoves();
    }

    // ---------- The turn ----------

    private void StartTurn(int player)
    {
        Turns++;
        Active = player;
        rerollReady = banked[player];
        rerollDie = -1;
        PickHotPoint();
        dice[0] = 1 + random.Next(6);
        dice[1] = 1 + random.Next(6);
        SetPhase(RunbackPhase.Rolling);
        Sfx.Play(RunbackSounds.Dice);
    }

    // The hot point: somewhere open that the mover might reach this turn.
    private void PickHotPoint()
    {
        var p = Active;
        var rear = Board.Rearmost(p);
        var options = Enumerable.Range(1, 24)
            .Where(pt => pt < rear && pt >= rear - 12 && Board.RivalAt(p, pt) <= 1)
            .ToList();
        var own = options.Count > 0 ? options[random.Next(options.Count)] : 1 + random.Next(24);
        HotPoint = ScreenPoint(p, own);
    }

    private void DiceLand()
    {
        shownDice[0] = dice[0];
        shownDice[1] = dice[1];
        Sfx.Play(Sfx.Click);
        var (x, y) = DieCentre(Active, rerollDie < 0 ? 0 : rerollDie);
        rings.Add(new Ring(x + (rerollDie < 0 ? 3 : 0), y, 1.3f, 10) { Color = PlayerColor(Active), AltColor = Dim(PlayerColor(Active), 0.4f) });
        if (dice[0] == dice[1]) Say(Active, "DOUBLES!", Gold, 30);
        rerollDie = -1;
        BeginMoves();
    }

    private void BeginMoves()
    {
        shownDice[0] = dice[0];
        shownDice[1] = dice[1];
        SetPhase(RunbackPhase.Move);
        left = BgBoard.Expand(dice);
        movesThisTurn = 0;
        autoPlay = false;
        clockFull = clockLeft = dice[0] == dice[1] ? DoublesClockSteps : ClockSteps;
        nextAutoAt = step + 12 + random.Next(10);
        Refresh();
        if (legal.Count == 0)
        {
            SetPhase(RunbackPhase.NoMoves);
            Sfx.Play(Sfx.Miss);
            Say(Active, "NO MOVES", Red, 36);
            Say(BgBoard.Rival(Active), IsComputer(Active) ? "CPU STUCK" : "RIVAL STUCK", Grey, 36);
        }
    }

    // Works out the legal moves and the computer's plan for the dice left, and offers the plan's next move.
    private void Refresh()
    {
        legal = Board.LegalMoves(Active, left);
        if (legal.Count == 0) { plan = new List<BgMove>(); return; }
        ai.Noise = IsComputer(Active) ? 1.2 : 0;
        plan = ai.BestTurn(Board, Active, left);
        var p = Active;
        legal = legal.OrderBy(m => SourceX(p, m)).ThenBy(m => m.Die).ToList();
        selected = plan.Count > 0 ? Math.Max(0, legal.FindIndex(m => m.From == plan[0].From && m.To == plan[0].To && m.Die == plan[0].Die)) : 0;
    }

    private void MoveStep()
    {
        if (flights.Count > 0) return;
        if (legal.Count == 0)
        {
            if (step - lastLandAt >= 10) EndTurn();
            return;
        }

        if (IsComputer(Active) || autoPlay)
        {
            if (IsComputer(Active) && movesThisTurn == 0 && rerollReady && step == nextAutoAt - 1 && ai.WantsReroll(Board, Active, dice))
            {
                Reroll();
                return;
            }
            if (step < nextAutoAt) return;
            if (autoPlay) AutoMoves++;
            Play(legal[selected]);
            nextAutoAt = step + FlightSteps + (autoPlay ? AutoEvery : 12 + random.Next(10));
            return;
        }

        var seat = seats[Active];
        clockLeft--;
        if (clockLeft > 0 && clockLeft <= 5 * StepsPerSecond && clockLeft % StepsPerSecond == 0)
            Sfx.Play(clockLeft / StepsPerSecond % 2 == 0 ? Sfx.TickTock : Sfx.Tock, 0.7f);
        if (clockLeft <= 0)
        {
            autoPlay = true;
            nextAutoAt = step + 4;
            Say(Active, "TOO SLOW!", Red, 40);
            shake.Start(6, 1, sidewaysOnly: true);
            return;
        }
        if (seat.Reroll && CanReroll(Active))
        {
            Reroll();
            return;
        }
        // The stick steps through the legal moves; held, it repeats.
        if (seat.Dx != seat.HeldDx)
        {
            seat.HeldDx = seat.Dx;
            seat.HeldSteps = 0;
            if (seat.Dx != 0) Cycle(seat.Dx);
        }
        else if (seat.Dx != 0 && ++seat.HeldSteps >= RepeatDelay && (seat.HeldSteps - RepeatDelay) % RepeatEvery == 0) Cycle(seat.Dx);
        if (seat.Play) Play(legal[selected]);
    }

    private void Cycle(int dx)
    {
        selected = (selected + dx + legal.Count) % legal.Count;
        Sfx.Play(Sfx.Tick, 0.6f);
        var (x, y) = SourceXY(Active, legal[selected]);
        particles.Add(x, y, 0, -0.3f, Dim(PlayerColor(Active), 0.6f), 6);
    }

    private void Reroll()
    {
        rerollReady = false;
        banked[Active] = false;
        Rerolls++;
        rerollDie = dice[0] <= dice[1] ? 0 : 1;
        dice[rerollDie] = 1 + random.Next(6);
        Say(Active, "RE-ROLL!", Gold, 30);
        Sfx.Play(RunbackSounds.Dice);
        var (x, y) = DieCentre(Active, rerollDie);
        particles.Burst(x - 2, y - 2, 5, 5, Gold, 10);
        SetPhase(RunbackPhase.Rolling);
    }

    private int lastLandAt;

    private void Play(BgMove m)
    {
        var p = Active;
        var r = BgBoard.Rival(p);
        var (fx, fy) = SourceXY(p, m);
        var toKey = (p, m.To);
        var arriving = Incoming(toKey);
        var (tx, ty) = m.To == BgMove.Off ? TrayXY(p, Board.BorneOff(p) + arriving) : SlotXY(p, m.To, Board[p, m.To] + arriving, Board[p, m.To] + arriving + 1);
        var hitPoint = m.Hit ? 25 - m.To : -1;
        Sfx.Play(Sfx.Click, pitch: IsComputer(p) ? 0.85f : 1);
        if (m.Hit) leaving[(r, hitPoint)] = 1;          // The blot stays drawn until it's struck.
        Board.Apply(p, m);
        if (m.Hit) incoming[(r, BgMove.Bar)] = Incoming((r, BgMove.Bar)) + 1;
        left = BgBoard.Without(left, m.Die);
        movesThisTurn++;
        MovesPlayed++;
        incoming[toKey] = arriving + 1;
        var hot = m.To != BgMove.Off && ScreenPoint(p, m.To) == HotPoint;
        var horizontalGap = Math.Abs(tx - fx);
        flights.Add(new Flight
        {
            Player = p, FromX = fx, FromY = fy, ToX = tx, ToY = ty, Start = step, Length = FlightSteps + (int)(horizontalGap / 12),
            Key = toKey, Lift = Math.Clamp(horizontalGap / 4f, 2, 8),
            OnLand = () =>
            {
                lastLandAt = step;
                Land(p, m, tx, ty, hot, hitPoint);
            },
        });
        Refresh();
    }

    private void Land(int p, BgMove m, float x, float y, bool hot, int hitPoint)
    {
        Sfx.Play(m.To == BgMove.Off ? Sfx.Coin : Sfx.Place, pitch: m.To == BgMove.Off ? 1 : IsComputer(p) ? 0.85f : 1);
        particles.Add(x, y, -0.4f, 0, Dim(PlayerColor(p), 0.5f), 6);
        particles.Add(x, y, 0.4f, 0, Dim(PlayerColor(p), 0.5f), 6);
        if (m.To == BgMove.Off)
        {
            particles.Burst(x - 2, y - 1, 4, 2, Gold, 8);
            rings.Add(new Ring(x, y, 1.0f, 6) { Color = Gold, AltColor = PlayerColor(p) });
        }
        if (m.Hit)
        {
            var r = BgBoard.Rival(p);
            Hits++;
            Sfx.Play(Sfx.Hit);
            leaving.Remove((r, hitPoint));
            particles.Burst(x - 2, y - 2, 4, 4, PlayerColor(r), 14);
            rings.Add(new Ring(x, y, 1.5f, 12) { Color = Red, AltColor = PlayerColor(p) });
            shake.Start(8, 1);
            hitStop.Trigger(4);
            flash.Start(2, Dim(Red, 0.25f));
            Say(p, "HIT!", PlayerColor(p), 36);
            Say(r, "YOU GOT HIT", Red, 36);
            var barKey = (r, BgMove.Bar);
            var (bx, by) = SlotXY(r, BgMove.Bar, Board.OnBar(r) - Incoming(barKey), Board.OnBar(r));
            flights.Add(new Flight
            {
                Player = r, FromX = x, FromY = y, ToX = bx, ToY = by, Start = step, Length = 12, Key = barKey, Lift = 6,
                OnLand = () => particles.Burst(bx - 1, by - 1, 3, 3, PlayerColor(r), 6),
            });
        }
        if (hot)
        {
            HotLandings++;
            Sfx.Play(Sfx.PowerUp, 0.7f);
            var already = banked[p];
            banked[p] = true;
            rings.Add(new Ring(x, y, 1.2f, 14) { Color = Gold, AltColor = Color.White });
            particles.Burst(x - 3, y - 3, 6, 6, Gold, 12);
            if (!m.Hit) Say(p, already ? "HOT POINT!" : "RE-ROLL WON!", Gold, 40);
        }
        if (Board.IsOver && Phase != RunbackPhase.GameEnd) StartGameEnd();
    }

    private void EndTurn()
    {
        if (Board.IsOver) return;
        StartTurn(BgBoard.Rival(Active));
    }

    // ---------- Games and the match ----------

    private void StartGameEnd()
    {
        lastWinner = Board.Winner;
        lastPoints = Board.Score();
        score[lastWinner] += lastPoints;
        Games++;
        legal = new List<BgMove>();
        SetPhase(RunbackPhase.GameEnd);
        flash.Start(3, Dim(PlayerColor(lastWinner), 0.3f));
        shake.Start(10, 1);
    }

    private void ShowResult()
    {
        var w = lastWinner;
        var kind = lastPoints == 3 ? "BACKGAMMON!" : lastPoints == 2 ? "GAMMON!" : $"+{lastPoints} POINT";
        Say(w, kind, PlayerColor(w), GameEndSteps);
        Say(BgBoard.Rival(w), lastPoints > 1 ? kind : IsComputer(w) ? "CPU +1" : "RIVAL +1", lastPoints > 1 ? Red : Grey, GameEndSteps);
        var (x, y) = ScoreXY(w, score[w] - 1);
        rings.Add(new Ring(x, y, 1.2f, 16) { Color = PlayerColor(w), AltColor = Gold });
    }

    private void AfterGame()
    {
        if (score[lastWinner] >= MatchPoints)
        {
            SetPhase(RunbackPhase.MatchOver);
            for (var p = 1; p <= 2; p++)
            {
                var won = p == lastWinner;
                var text = won ? IsComputer(p) ? "CPU WINS" : "MATCH WON!" : IsComputer(lastWinner) ? "CPU WINS" : "MATCH LOST";
                Say(p, text, won ? PlayerColor(p) : Grey, MatchOverSteps + 60);
            }
            return;
        }
        Board = new BgBoard();
        banked[1] = banked[2] = false;
        incoming.Clear();
        leaving.Clear();
        HotPoint = 0;
        SetPhase(RunbackPhase.Intro);
        phaseAt = step - IntroSteps + 30;
    }

    private void Firework()
    {
        var c = PlayerColor(lastWinner);
        float x = 8 + random.Next(48), y = lastWinner == 1 ? 34 + random.Next(20) : 10 + random.Next(20);
        for (var i = 0; i < 14; i++)
        {
            var a = i * MathF.PI * 2 / 14;
            particles.Add(x, y, MathF.Cos(a) * 0.8f, MathF.Sin(a) * 0.8f, i % 3 == 0 ? Gold : c, 18);
        }
    }

    // ---------- Flights ----------

    private int Incoming((int, int) key) => incoming.TryGetValue(key, out var n) ? n : 0;

    private void StepFlights()
    {
        for (var i = flights.Count - 1; i >= 0; i--)
        {
            var f = flights[i];
            if (step - f.Start < f.Length) continue;
            flights.RemoveAt(i);
            var n = Incoming(f.Key) - 1;
            if (n <= 0) incoming.Remove(f.Key); else incoming[f.Key] = n;
            f.OnLand?.Invoke();
        }
    }

    // ---------- Helpers ----------

    private void Say(int player, string text, Color color, int steps)
    {
        var seat = seats[player];
        seat.Text = text;
        seat.TextColor = color;
        seat.TextUntil = step + steps;
    }
}
