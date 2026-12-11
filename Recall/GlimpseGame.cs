using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace Recall;

public enum GlimpseMode
{
    /// <summary>Levels on a 7x7 grid with three lives.</summary>
    Solo,
    /// <summary>Two players, each on their own half facing them, racing to paint the same pattern.</summary>
    Race,
}

public enum GlimpsePhase
{
    Intro,
    Look,
    Recall,
    Result,
    Over,
}

/// <summary>
/// Glimpse: a pattern of lit cells flashes up, then goes dark, and you paint it back from memory.
/// Move with the stick; Green marks a cell (press again to clear it). It checks itself once you've
/// marked as many cells as there were.
///
/// Solo: a 7x7 grid. Level 1 lights 4 cells and each level adds one, shown a little more briefly.
/// From level 6 the pattern comes in green and blue: mark green cells with Green and blue ones with
/// Blue. Levels 8, 11, 14... are turned rounds: paint the pattern turned a quarter turn clockwise.
/// A wrong answer costs one of three lives and you try that level again with a new pattern.
///
/// Race (2P): each player has a 5x5 grid on their half of the panel, the right way up for them.
/// Both see the same pattern; the first to paint it correctly takes the point. A wrong answer locks
/// you out of that round. First to five points wins.
/// </summary>
public sealed class GlimpseGame : IDuoPlayableGameElement, IOwnButtonLights, IHighScoreGame, IClockTimed
{
    public const int Lives = 3;
    public const int PointsToWin = 5;
    private const int RaceRecallLimit = 20 * Stepper.StepsPerSecond;
    private const int ResultSteps = 54;
    private const int OverSteps = 150;

    private static readonly Color CellOff = Color.FromArgb(14, 20, 34);
    private static readonly Color MissColor = Color.FromArgb(110, 22, 22);
    private static readonly Color WrongColour = Color.FromArgb(255, 170, 0);

    private sealed class Player
    {
        public readonly Seat Seat = new();
        public readonly Dictionary<int, Buttons> Marks = new();
        public int Cursor;
        public bool Locked;
        public int Points;
        public int BumpUntil;
    }

    private readonly GlimpseMode mode;
    private readonly Stepper stepper;
    private readonly Random random;
    private readonly Player[] players = { null!, new(), new() };
    private readonly Particles particles = new(gravity: 0f);
    private readonly Particles particles2 = new(gravity: 0f);   // Player 2's half, in their own coordinates.
    private readonly FloatingText pops = new();
    private readonly ScreenShake shake = new();
    private readonly Dictionary<int, Buttons> pattern = new();

    private int step;
    private int phaseAt;
    private int introSteps;
    private int roundWinner;
    private bool lastPerfect;
    private bool p2Darkened;

    public GlimpseGame(GlimpseMode mode = GlimpseMode.Solo, Func<double>? clockMs = null, Random? random = null)
    {
        this.mode = mode;
        stepper = new Stepper(clockMs);
        this.random = random ?? new Random();
        LivesLeft = Lives;
        NewRound(newLevel: true);
    }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "recall-glimpse";
    public string HighScoreTitle => "RECALL GLIMPSE";
    public int FinalScore => mode == GlimpseMode.Solo ? Score : 0;

    // Read-only views, for tests and tools.
    public GlimpseMode Mode => mode;
    public GlimpsePhase Phase { get; private set; }
    public int Level { get; private set; } = 1;
    public int Round { get; private set; }
    public int LivesLeft { get; private set; }
    public int Score { get; private set; }
    public int Steps => step;
    public int GridSize => mode == GlimpseMode.Solo ? 7 : 5;
    public int Count { get; private set; }
    public bool TwoColours => mode == GlimpseMode.Solo && Level >= 6;
    public bool Turned => mode == GlimpseMode.Solo && Level >= 8 && Level % 3 == 2;
    public IReadOnlyDictionary<int, Buttons> Pattern => pattern;
    public IReadOnlyDictionary<int, Buttons> Marks(int player) => players[player].Marks;
    public int Cursor(int player) => players[player].Cursor;
    public bool Locked(int player) => players[player].Locked;
    public int Points(int player) => players[player].Points;
    public bool LastPerfect => lastPerfect;

    public bool CanAct(int player) => Phase == GlimpsePhase.Recall && !players[player].Locked && (player == 1 || mode == GlimpseMode.Race);

    /// <summary>The cells to paint: the pattern, turned a quarter clockwise on turned rounds.</summary>
    public Dictionary<int, Buttons> Answer()
    {
        if (!Turned) return new Dictionary<int, Buttons>(pattern);
        var n = GridSize;
        return pattern.ToDictionary(kv => (kv.Key % n) * n + (n - 1 - kv.Key / n), kv => kv.Value);
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode == GlimpseMode.Solo)
        {
            if (!p2Darkened) console.LightButtons(false, false, false, false);
            p2Darkened = true;
            return;
        }
        PlayerInput(2, new PlayerConsoleInversionDecorator(console));
    }

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = players[player].Seat;
        var active = CanAct(player);
        if (active) seat.Read(console);
        else seat.Idle();
        seat.Light(console, step, green: active, blue: active && TwoColours);
    }

    // ---------- Update ----------

    public void Update()
    {
        var due = stepper.Due();
        for (var i = 0; i < due; i++) Step();
    }

    private int LookSteps => mode == GlimpseMode.Solo ? Math.Max(30, 60 - 2 * Level) : 45;

    private void Step()
    {
        step++;
        particles.Update();
        particles2.Update();
        pops.Update();
        shake.Update();
        var t = step - phaseAt;
        switch (Phase)
        {
            case GlimpsePhase.Intro:
                if (t >= introSteps)
                {
                    Sfx.Play(Sfx.Spawn, 0.7f);
                    Enter(GlimpsePhase.Look);
                }
                break;
            case GlimpsePhase.Look:
                if (t >= LookSteps)
                {
                    for (var p = 1; p <= 2; p++) players[p].Seat.Idle();
                    Sfx.Play(Sfx.Swish);
                    Enter(GlimpsePhase.Recall);
                }
                break;
            case GlimpsePhase.Recall:
                for (var p = 1; p <= 2; p++)
                    if (CanAct(p)) PlayerStep(p);
                if (Phase == GlimpsePhase.Recall && mode == GlimpseMode.Race && t >= RaceRecallLimit) EndRace(0);
                break;
            case GlimpsePhase.Result:
                if (t < ResultSteps) break;
                if (mode == GlimpseMode.Solo)
                {
                    if (LivesLeft <= 0) Enter(GlimpsePhase.Over);
                    else NewRound(lastPerfect);
                }
                else if (players[1].Points >= PointsToWin || players[2].Points >= PointsToWin) Enter(GlimpsePhase.Over);
                else NewRound(true);
                break;
            case GlimpsePhase.Over:
                if (t >= OverSteps && State == GameOverState.None)
                    State = mode == GlimpseMode.Solo ? GameOverState.EndOfGame
                        : players[1].Points > players[2].Points ? GameOverState.Player1Wins : GameOverState.Player2Wins;
                break;
        }
    }

    private void Enter(GlimpsePhase phase)
    {
        Phase = phase;
        phaseAt = step;
    }

    private void NewRound(bool newLevel)
    {
        Round++;
        var n = GridSize;
        Count = mode == GlimpseMode.Solo ? Math.Min(3 + Level, 20) : Math.Min(3 + Round, 12);
        pattern.Clear();
        while (pattern.Count < Count)
        {
            var cell = random.Next(n * n);
            if (pattern.ContainsKey(cell)) continue;
            pattern[cell] = TwoColours && random.Next(2) == 0 ? Buttons.Blue : Buttons.Green;
        }
        if (TwoColours && pattern.Values.Distinct().Count() < 2)
            pattern[pattern.Keys.First()] = pattern.Values.First() == Buttons.Green ? Buttons.Blue : Buttons.Green;
        for (var p = 1; p <= 2; p++)
        {
            players[p].Marks.Clear();
            players[p].Locked = false;
            players[p].Cursor = n * n / 2;
        }
        roundWinner = 0;
        introSteps = newLevel ? 40 : 20;
        Enter(GlimpsePhase.Intro);
    }

    private void PlayerStep(int p)
    {
        var pl = players[p];
        var n = GridSize;
        var (dx, dy) = pl.Seat.Move();
        if (dx != 0 || dy != 0)
        {
            var x = Math.Clamp(pl.Cursor % n + dx, 0, n - 1);
            var y = Math.Clamp(pl.Cursor / n + dy, 0, n - 1);
            if (y * n + x != pl.Cursor) Sfx.Play(Sfx.Tick, 0.5f);
            pl.Cursor = y * n + x;
        }
        var presses = pl.Seat.TakePresses();
        Buttons paint;
        if (presses.HasFlag(Buttons.Green)) paint = Buttons.Green;
        else if (presses.HasFlag(Buttons.Blue)) paint = TwoColours ? Buttons.Blue : Buttons.Green;
        else return;

        if (pl.Marks.TryGetValue(pl.Cursor, out var had) && had == paint)
        {
            pl.Marks.Remove(pl.Cursor);
            Sfx.Play(Sfx.Click, 0.6f, 0.85f);
        }
        else
        {
            pl.Marks[pl.Cursor] = paint;
            Sfx.Play(paint == Buttons.Blue ? Sfx.Click : Sfx.Place, 0.8f);
        }
        if (pl.Marks.Count == Count) Check(p);
    }

    private void Check(int p)
    {
        var pl = players[p];
        var answer = Answer();
        var right = answer.Count(kv => pl.Marks.TryGetValue(kv.Key, out var c) && c == kv.Value);
        var perfect = right == Count;

        if (mode == GlimpseMode.Solo)
        {
            lastPerfect = perfect;
            Sfx.Play(perfect ? Sfx.LevelUp : Sfx.Miss);
            if (perfect)
            {
                var points = Count * Level;
                Score += points;
                pops.Add($"+{points}", 32, 1, RecallColors.Gold, 40);
                foreach (var cell in answer.Keys)
                {
                    var (x, y) = CellXY(cell);
                    particles.Burst(x, y, CellSize, CellSize, RecallColors.Good, 4);
                }
                Level++;
            }
            else
            {
                LivesLeft--;
                shake.Start(10, 2);
            }
            Enter(GlimpsePhase.Result);
            return;
        }

        if (perfect) EndRace(p);
        else
        {
            pl.Locked = true;
            Sfx.Play(Sfx.Error, 0.7f);
            pl.BumpUntil = step + 12;
            if (players[1].Locked && players[2].Locked) EndRace(0);
        }
    }

    private void EndRace(int winner)
    {
        roundWinner = winner;
        Sfx.Play(winner > 0 ? Sfx.LevelUp : Sfx.Miss);
        if (winner > 0)
        {
            players[winner].Points++;
            var fx = winner == 1 ? particles : particles2;
            foreach (var cell in pattern.Keys)
            {
                var (x, y) = CellXY(cell);
                fx.Burst(x, y, CellSize, CellSize, RecallColors.Player(winner), 3);
            }
        }
        Enter(GlimpsePhase.Result);
    }

    // ---------- Drawing ----------

    private int CellSize => mode == GlimpseMode.Solo ? 7 : 5;
    private int Pitch => CellSize + 1;
    private (int X, int Y) CellXY(int cell) => mode == GlimpseMode.Solo
        ? (4 + cell % 7 * 8, 8 + cell / 7 * 8)
        : (18 + cell % 5 * 6, 34 + cell / 5 * 6);

    public void Draw(IDisplay display)
    {
        var d = new OffsetDisplay(display);
        shake.Apply(d);
        if (mode == GlimpseMode.Solo)
        {
            DrawSoloHud(display);
            DrawGrid(d, 1);
            particles.Draw(d);
            pops.Draw(display);
            if (Phase == GlimpsePhase.Intro && introSteps > 20) DrawLevelBanner(display);
            if (Phase == GlimpsePhase.Over && step - phaseAt >= 10)
            {
                Gfx.Panel(display, 8, 24, 48, 15, RecallColors.Gold);
                TinyFont.DrawCentered(display, 32, 26, Color.White, $"LEVEL {Level}");
                TinyFont.DrawCentered(display, 32, 32, RecallColors.Gold, Score.ToString());
            }
            return;
        }

        var rotated = new RotatedDisplay(display);
        for (var p = 1; p <= 2; p++)
        {
            IDisplay half = p == 1 ? display : rotated;
            Gfx.Fill(half, 0, 32, 64, 1, Color.FromArgb(24, 24, 34));
            DrawGrid(half, p);
            DrawRaceSide(half, p);
            (p == 1 ? particles : particles2).Draw(half);
            if (Phase == GlimpsePhase.Over && step - phaseAt >= 10)
            {
                var won = players[p].Points > players[3 - p].Points;
                Gfx.Panel(half, 8, 40, 48, 15, RecallColors.Player(p));
                TinyFont.DrawCentered(half, 32, 42, RecallColors.Gold, won ? "YOU WIN" : "YOU LOSE");
                TinyFont.DrawCentered(half, 32, 48, Color.White, $"{players[p].Points} - {players[3 - p].Points}");
            }
        }
    }

    private void DrawSoloHud(IDisplay display)
    {
        TinyFont.Draw(display, 1, 1, Color.FromArgb(122, 138, 168), $"LV{Level}");
        for (var i = 0; i < Lives; i++)
            Gfx.Fill(display, 52 + i * 4, 2, 3, 3, i < LivesLeft ? RecallColors.Bad : Color.FromArgb(48, 16, 16));
        string? label = Phase switch
        {
            GlimpsePhase.Intro or GlimpsePhase.Look => Turned ? "TURN" : "LOOK",
            GlimpsePhase.Recall => (Count - players[1].Marks.Count).ToString(),
            _ => null,
        };
        if (label == null) return;
        var color = Phase == GlimpsePhase.Recall ? Color.FromArgb(64, 200, 255) : Turned ? Color.FromArgb(200, 120, 255) : RecallColors.Gold;
        if (Phase == GlimpsePhase.Recall && Turned) label = "TURN " + label;
        TinyFont.DrawCentered(display, 32, 1, color, label);
    }

    private void DrawLevelBanner(IDisplay display)
    {
        var sub = Turned ? "TURN IT RIGHT" : Level == 6 ? "GREEN + BLUE" : $"{Count} LIGHTS";
        var w = Math.Max(TinyFont.Width(sub), TinyFont.Width($"LEVEL {Level}")) + 6;
        Gfx.Panel(display, 32 - w / 2, 26, w, 15, RecallColors.P1);
        TinyFont.DrawCentered(display, 32, 28, RecallColors.Gold, $"LEVEL {Level}");
        TinyFont.DrawCentered(display, 32, 34, Color.White, sub);
    }

    private static Color Paint(Buttons b) => b == Buttons.Blue ? Color.FromArgb(40, 120, 255) : Color.FromArgb(40, 230, 90);

    private void DrawGrid(IDisplay d, int p)
    {
        var pl = players[p];
        var n = GridSize;
        var showResult = Phase is GlimpsePhase.Result or GlimpsePhase.Over;
        var answer = showResult ? Answer() : null;
        for (var cell = 0; cell < n * n; cell++)
        {
            var (x, y) = CellXY(cell);
            var color = CellOff;
            if (Phase == GlimpsePhase.Look && pattern.TryGetValue(cell, out var shown))
                color = TwoColours ? Paint(shown) : RecallColors.Gold;
            else if (Phase == GlimpsePhase.Recall && pl.Marks.TryGetValue(cell, out var mark))
                color = pl.Locked ? RecallColors.Dim(Paint(mark), 0.35f) : Paint(mark);
            else if (answer != null)
            {
                var want = answer.TryGetValue(cell, out var w) ? w : Buttons.None;
                var got = pl.Marks.TryGetValue(cell, out var m) ? m : Buttons.None;
                if (want != Buttons.None && got == want) color = TwoColours ? Paint(want) : RecallColors.Good;
                else if (want != Buttons.None && got != Buttons.None) color = WrongColour;
                else if (want != Buttons.None) color = step / 6 % 2 == 0 ? MissColor : RecallColors.Dim(MissColor, 0.5f);
                else if (got != Buttons.None) color = RecallColors.Bad;
            }
            Gfx.Fill(d, x, y, CellSize, CellSize, color);
        }
        if (Phase == GlimpsePhase.Recall && !pl.Locked && step / 5 % 4 != 3)
        {
            var (cx, cy) = CellXY(pl.Cursor);
            Gfx.Box(d, cx - 1, cy - 1, CellSize + 2, CellSize + 2, mode == GlimpseMode.Solo ? Color.White : RecallColors.Player(p));
        }
    }

    // Race: points on the left of each half, the round's state on the right.
    private void DrawRaceSide(IDisplay d, int p)
    {
        var pl = players[p];
        var color = RecallColors.Player(p);
        TinyFont.Draw(d, 4, 41, color, pl.Points.ToString(), 2);
        for (var i = 0; i < PointsToWin; i++)
            Gfx.Fill(d, 3 + i * 2, 55, 1, 3, i < pl.Points ? color : RecallColors.Dim(color, 0.2f));

        string text;
        var tc = Color.White;
        switch (Phase)
        {
            case GlimpsePhase.Intro:
                text = $"R{Round}";
                tc = RecallColors.Gold;
                break;
            case GlimpsePhase.Look:
                text = "LOOK";
                tc = RecallColors.Gold;
                break;
            case GlimpsePhase.Recall:
                text = pl.Locked ? "X" : (Count - pl.Marks.Count).ToString();
                tc = pl.Locked ? RecallColors.Bad : Color.FromArgb(64, 200, 255);
                break;
            case GlimpsePhase.Result:
                text = roundWinner == p ? "+1" : roundWinner == 0 ? "-" : "";
                tc = RecallColors.Gold;
                break;
            default:
                text = "";
                break;
        }
        if (text.Length > 0) TinyFont.DrawCentered(d, 56, 45, tc, text);
    }
}
