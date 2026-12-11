using System.Diagnostics;
using System.Drawing;
using Chess.Bits;
using Chess.Rules;
using Core;
using Core.Effects;
using Core.Sounds;
using Core.Inputs;

namespace Chess;

public enum ChessMode
{
    /// <summary>Classic chess, player 1 (gold, white) against the computer.</summary>
    Classic1P,
    /// <summary>Classic chess face to face; player 2 (ice, black) sits at the far end.</summary>
    Classic2P,
    /// <summary>Real-time chess against the computer: no turns, every piece cools down after it moves.</summary>
    Rush1P,
    /// <summary>Real-time chess for two, both moving at once.</summary>
    Rush2P,
    /// <summary>Mate Rush: a timed run of puzzles for one player, with a high-score table.</summary>
    MateRush,
}

/// <summary>
/// Chess on the 64x64 panel: a 56x56 board of 7-pixel squares, with a strip above and below for
/// each player and a bar down each side. Gold (white) plays from the near end, ice (black) from
/// the far end.
///
/// Controls: the stick moves your cursor; Green picks a piece up and puts it down on a lit
/// square. In Classic, hold Blue to see every square your opponent attacks, and in 1P Red takes
/// back your last move. In Rush, Blue jumps to your next ready piece and Red drops what you hold.
/// In Mate Rush, Blue skips a puzzle.
///
/// Runs in fixed 30-per-second steps timed by a clock, so its speed doesn't depend on frame time.
/// </summary>
public partial class ChessGame : IDuoPlayableGameElement, IOwnButtonLights, IDisposable, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;

    // Layout.
    internal const int Origin = 4;
    internal const int Pitch = 7;

    // Timing, in steps.
    private const int RepeatDelay = 7;       // A held stick waits 233 ms...
    private const int RepeatEvery = 3;       // ...then moves a square every 100 ms.
    internal const int SlideSteps = 5;       // A move glides over 167 ms.
    private const int IntroSteps = 30;

    internal static readonly Color Gold = Color.FromArgb(255, 214, 150);
    internal static readonly Color Ice = Color.FromArgb(90, 200, 255);
    internal static readonly Color Red = Color.FromArgb(255, 64, 44);
    internal static readonly Color Lime = Color.FromArgb(110, 255, 140);
    internal static readonly Color[] PlayerColors = { Color.Empty, Gold, Ice };

    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Position pos = new();
    private readonly Seat[] seats = { null!, new(1), new(2) };

    // Effects. Particles, afterimages and the shake are in screen coordinates; pop-ups face their player.
    private readonly Particles particles = new(gravity: 0.05f);
    private readonly Afterimage trails = new(0.35f);
    private readonly FloatingText[] pops = { null!, new(), new() };
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly GridDissolve dissolve = new();
    private readonly List<Slide> slides = new();

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private Phase phase;
    private int phaseAt;
    private int busyUntil;
    private (string Text, Color Color, string? Sub, int Until, bool Both)? banner;

    private enum Phase { Picking, Intro, Play, Finale }

    /// <summary>A piece gliding from one square to another, and what it takes when it lands.</summary>
    private sealed record Slide(int Piece, int From, int To, int Start, int Captured, int CapturedSq, bool Checks, bool Promotes = false);

    internal sealed class Seat
    {
        public Seat(int player) => Player = player;
        public readonly int Player;
        public int Cursor;
        public int? Held;
        public bool Left, Right, Up, Down;
        public bool GreenWas = true, BlueWas = true, RedWas = true, BlueDown;
        public bool PendingGreen, PendingBlue, PendingRed;
        public int HeldDx, HeldDy, HeldSteps;
        public int BumpUntil = -100;
        public List<Move>? Promotion;          // Choosing what a pawn becomes.
        public int PromotionIndex;
        public (bool Red, bool Green, bool Blue)? LightsShown;
        public int LightsWrittenAt = int.MinValue;
        public readonly List<(int Ply, int Type)> Captured = new();
    }

    public ChessGame(ChessMode mode = ChessMode.Classic2P, Func<double>? clockMs = null, Random? random = null, Strength? strength = null,
        string? startFen = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        Mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        seats[1].Cursor = Sq.Parse("e2");
        seats[2].Cursor = Sq.Parse("e7");
        Strength = strength ?? Rules.Strength.Normal;
        if (startFen != null) pos.Load(startFen);   // Tests start from set positions.
        if (mode == ChessMode.MateRush)
        {
            phase = Phase.Play;
            StartMateRush();
        }
        else if (IsSolo && strength == null) phase = Phase.Picking;
        else BeginIntro();
    }

    public ChessMode Mode { get; }
    public Strength Strength { get; private set; }
    public GameOverState State { get; private set; } = GameOverState.None;

    // Read-only views, for tests and tools.
    public Position Position => pos;
    public int Steps => step;
    public bool Picking => phase == Phase.Picking;
    public bool Playing => phase == Phase.Play;
    public bool IsFinished => phase == Phase.Finale;
    public int Cursor(int player) => seats[player].Cursor;
    public int? Held(int player) => seats[player].Held;
    public bool Choosing(int player) => seats[player].Promotion != null;
    public IReadOnlyList<int> CapturedBy(int player) => seats[player].Captured.Select(c => c.Type).ToList();
    public int MovesMade { get; private set; }

    /// <summary>True when this player's Green would be acted on now.</summary>
    public bool CanAct(int player) => phase == Phase.Play && !IsComputer(player) && step >= busyUntil &&
        (IsRush ? !rushOver && (player == 1 || Mode == ChessMode.Rush2P)
            : Mode == ChessMode.MateRush ? player == 1 && mateStage == MateStage.Solving
            : ColourOf(player) == pos.Side && outcome == Outcome.None);

    private bool IsRush => Mode is ChessMode.Rush1P or ChessMode.Rush2P;
    private bool IsClassic => Mode is ChessMode.Classic1P or ChessMode.Classic2P;
    private bool IsSolo => Mode is ChessMode.Classic1P or ChessMode.Rush1P or ChessMode.MateRush;
    internal bool IsComputer(int player) => player == 2 && Mode is ChessMode.Classic1P or ChessMode.Rush1P;
    private static int ColourOf(int player) => player - 1;
    private static int PlayerOf(int piece) => P.ColourOf(piece) + 1;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    // Player 2 sits at the far end, so their stick is turned round to match what they see.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (IsSolo) return;
        PlayerInput(2, new PlayerConsoleInversionDecorator(console));
    }

    /// <summary>True when this player's controller matters right now (each read is a slow I2C transfer).</summary>
    private bool Listening(int player)
    {
        if (IsComputer(player)) return false;
        return phase switch
        {
            Phase.Picking => player == 1,
            Phase.Intro or Phase.Finale => false,
            _ => IsRush || Mode == ChessMode.MateRush ? player == 1 || Mode == ChessMode.Rush2P : ColourOf(player) == pos.Side,
        };
    }

    private void PlayerInput(int player, IPlayerConsole console)
    {
        var seat = seats[player];
        var listening = Listening(player);
        if (listening)
        {
            var stick = console.ReadJoystick();
            var buttons = console.ReadButtons();
            seat.Left = stick.IsLeft();
            seat.Right = stick.IsRight();
            seat.Up = stick.IsUp();
            seat.Down = stick.IsDown();
            var green = buttons.IsGreenPushed();
            var blue = buttons.IsBluePushed();
            var red = buttons.IsRedPushed();
            if (green && !seat.GreenWas) seat.PendingGreen = true;
            if (blue && !seat.BlueWas) seat.PendingBlue = true;
            if (red && !seat.RedWas) seat.PendingRed = true;
            seat.GreenWas = green;
            seat.BlueWas = blue;
            seat.RedWas = red;
            seat.BlueDown = blue;
        }
        else
        {
            seat.Left = seat.Right = seat.Up = seat.Down = false;
            seat.BlueDown = false;
        }

        // Lights are written only when they change, or every half second.
        (bool Red, bool Green, bool Blue) lights = listening ? Lights(seat) : (false, false, false);
        if (lights == seat.LightsShown && step - seat.LightsWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: false);
        seat.LightsShown = lights;
        seat.LightsWrittenAt = step;
    }

    private (bool Red, bool Green, bool Blue) Lights(Seat seat)
    {
        if (phase == Phase.Picking) return (false, true, false);
        if (phase != Phase.Play) return (false, false, false);
        if (seat.Promotion != null) return (true, true, false);
        var green = GreenWouldAct(seat);
        return Mode switch
        {
            ChessMode.Classic1P => (pos.Ply >= 2 && step >= busyUntil, green, true),
            ChessMode.Classic2P => (seat.Held != null, green, true),
            ChessMode.MateRush => (seat.Held != null, green, mateStage == MateStage.Solving),
            _ => (seat.Held != null, green, true),
        };
    }

    // ---------- Clock ----------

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
        trails.Update();
        pops[1].Update();
        pops[2].Update();
        shake.Update();
        UpdateSlides();
        if (banner != null && step >= banner.Value.Until) banner = null;

        switch (phase)
        {
            case Phase.Picking:
                PickStep();
                break;
            case Phase.Intro:
                IntroStep();
                break;
            case Phase.Play:
                if (IsClassic) ClassicStep();
                else if (IsRush) RushStep();
                else MateStep();
                break;
            case Phase.Finale:
                FinaleStep();
                break;
        }
    }

    // ---------- Choosing the computer's strength ----------

    private void PickStep()
    {
        var seat = seats[1];
        var dy = (seat.Down ? 1 : 0) - (seat.Up ? 1 : 0);
        if (dy != seat.HeldDy)
        {
            seat.HeldDy = dy;
            if (dy != 0)
            {
                var before = Strength;
                Strength = (Strength)Math.Clamp((int)Strength + dy, 0, 2);
                if (Strength != before) Sfx.Play(Sfx.Tick, 0.6f);
            }
        }
        if (seat.PendingGreen)
        {
            seat.PendingGreen = false;
            BeginIntro();
        }
        seat.PendingBlue = seat.PendingRed = false;
    }

    private void BeginIntro()
    {
        phase = Phase.Intro;
        phaseAt = step;
        if (IsClassic && IsComputer(2)) classicAi = new ChessAi(Strength, new Random(random.Next()));
        foreach (var seat in seats.Skip(1)) seat.HeldDx = seat.HeldDy = 0;
    }

    private void IntroStep()
    {
        var since = step - phaseAt;
        // The armies arrive: pawns first, then the back ranks with a sparkle.
        if (since == 6 || since == 12)
            for (var s = 0; s < 64; s++)
            {
                var row = Sq.Y(s);
                if (pos.Board[s] != 0 && (since == 6 ? row is 1 or 6 : row is 0 or 7)) Sparkle(s, PieceColor(pos.Board[s]), 2);
            }
        if (since < IntroSteps) return;
        phase = Phase.Play;
        phaseAt = step;
        foreach (var seat in seats.Skip(1)) seat.PendingGreen = seat.PendingBlue = seat.PendingRed = false;
        if (IsRush) StartRush();
    }

    /// <summary>Whether a piece is drawn yet during the intro.</summary>
    private bool IntroShows(int s)
    {
        if (phase != Phase.Intro) return true;
        var since = step - phaseAt;
        var row = Sq.Y(s);
        return row is 1 or 6 ? since >= 6 : since >= 12;
    }

    // ---------- Moving the cursor ----------

    // Stick: one square at once, then repeats while held.
    private static void MoveCursor(Seat seat)
    {
        var dx = (seat.Right ? 1 : 0) - (seat.Left ? 1 : 0);
        var dy = (seat.Down ? 1 : 0) - (seat.Up ? 1 : 0);
        if (dx != seat.HeldDx || dy != seat.HeldDy)
        {
            seat.HeldDx = dx;
            seat.HeldDy = dy;
            seat.HeldSteps = 0;
            if (dx != 0 || dy != 0) Nudge(seat, dx, dy);
            return;
        }
        if (dx == 0 && dy == 0) return;
        seat.HeldSteps++;
        if (seat.HeldSteps >= RepeatDelay && (seat.HeldSteps - RepeatDelay) % RepeatEvery == 0) Nudge(seat, dx, dy);
    }

    private static void Nudge(Seat seat, int dx, int dy)
    {
        var x = Math.Clamp(Sq.X(seat.Cursor) + dx, 0, 7);
        var y = Math.Clamp(Sq.Y(seat.Cursor) + dy, 0, 7);
        var to = Sq.At(x, y);
        if (to != seat.Cursor) Sfx.Play(Sfx.Tick, 0.6f);
        seat.Cursor = to;
    }

    private void Bump(Seat seat)
    {
        seat.BumpUntil = step + 8;
        Sfx.Play(Sfx.Error, 0.7f);
        shake.Start(3);
    }

    // The promotion chooser: left and right pick the piece, Green takes it, Red goes back.
    private void PromotionStep(Seat seat, Action<Move> commit)
    {
        var dx = (seat.Right ? 1 : 0) - (seat.Left ? 1 : 0);
        // Player 2's stick is already turned round, and the chooser faces them, so "right" on screen is their left.
        if (seat.Player == 2 && FacesPlayer2) dx = -dx;
        if (dx != seat.HeldDx)
        {
            seat.HeldDx = dx;
            if (dx != 0)
            {
                seat.PromotionIndex = (seat.PromotionIndex + dx + 4) % 4;
                Sfx.Play(Sfx.Tick, 0.6f);
            }
        }
        if (seat.PendingRed)
        {
            seat.PendingRed = false;
            seat.Promotion = null;
            Sfx.Play(Sfx.Back, 0.8f);
            return;
        }
        if (!seat.PendingGreen) return;
        seat.PendingGreen = false;
        var move = seat.Promotion![seat.PromotionIndex];
        seat.Promotion = null;
        seat.Held = null;
        commit(move);
    }

    /// <summary>The four promotion choices for a pawn move, queen first.</summary>
    private static List<Move> PromotionChoices(IEnumerable<Move> moves) =>
        moves.OrderBy(m => m.Promo switch { P.Queen => 0, P.Rook => 1, P.Bishop => 2, _ => 3 }).ToList();

    // ---------- Making a move, with its animation and effects ----------

    /// <summary>Plays a move on the board and starts it gliding. Effects happen when it lands.</summary>
    private void Animate(Move m)
    {
        var piece = pos.Board[m.From];
        var capSq = (m.Flags & MoveFlags.EnPassant) != 0 ? m.To + (piece > 0 ? 8 : -8) : m.To;
        var captured = pos.Board[capSq];
        pos.Make(m);
        MovesMade++;
        var checks = IsClassic || Mode == ChessMode.MateRush ? pos.InCheck() : false;
        slides.Add(new Slide(m.Promo != 0 ? pos.Board[m.To] : piece, m.From, m.To, step, captured, capSq, checks, m.Promo != 0));
        if ((m.Flags & MoveFlags.Castle) != 0)
        {
            var (rf, rt) = m.To switch { 62 => (63, 61), 58 => (56, 59), 6 => (7, 5), _ => (0, 3) };
            slides.Add(new Slide(pos.Board[rt], rf, rt, step, 0, -1, false));
        }
        var (fx, fy) = TopLeft(m.From);
        var (tx, ty) = TopLeft(m.To);
        trails.AddPath(fx + 1, fy + 1, tx + 1, ty + 1, 5, 6, PieceColor(piece), 6);
        busyUntil = Math.Max(busyUntil, step + SlideSteps + 1);
        if (captured != 0) seats[PlayerOf(piece)].Captured.Add((pos.Ply, P.Type(captured)));
    }

    private void UpdateSlides()
    {
        for (var i = slides.Count - 1; i >= 0; i--)
        {
            var s = slides[i];
            if (step - s.Start < SlideSteps) continue;
            slides.RemoveAt(i);
            Land(s);
        }
    }

    // A piece arrives: whatever it took shatters into its own pixels, and big captures shake the board.
    private void Land(Slide s)
    {
        Sfx.Play(s.Captured != 0 ? Sfx.Hit : Sfx.Place, pitch: IsComputer(PlayerOf(s.Piece)) ? 0.85f : 1);
        if (s.Captured != 0)
        {
            var (x, y) = TopLeft(s.CapturedSq);
            var color = PieceColor(s.Captured);
            var push = (Sq.X(s.To) - Sq.X(s.From)) * 0.25f;
            foreach (var (px, py) in Glyphs.Pixels(P.Type(s.Captured)))
                particles.Add(x + 1 + px, y + 1 + py, push + Rand(-0.6f, 0.6f), Rand(-1.2f, 0.3f), color, (int)Rand(14, 26));
            var type = P.Type(s.Captured);
            if (type is P.Queen or P.King)
            {
                hitStop.Trigger(4);
                shake.Start(8, 1);
                flash.Start(3, ColorFx.Dim(color, 0.18f));
            }
            else if (type is P.Rook or P.Knight or P.Bishop) shake.Start(3);
        }
        else Sparkle(s.To, PieceColor(s.Piece), 3);

        if (s.Promotes)
        {
            Sparkle(s.To, Color.White, 14);
            Sfx.Play(Sfx.PowerUp, 0.8f);
            shake.Start(4);
        }

        if (s.Checks)
        {
            var checked_ = P.ColourOf(s.Piece) ^ 1;
            var king = pos.KingSq[checked_];
            if (king >= 0)
            {
                Sparkle(king, Red, 8);
                Sfx.Play(ChessSounds.Check);
                var player = checked_ + 1;
                if (!IsComputer(player) && phase == Phase.Play) Pop(player, king, "CHECK", Red);
            }
        }
    }

    private void Sparkle(int square, Color color, int count)
    {
        var (x, y) = TopLeft(square);
        for (var i = 0; i < count; i++)
        {
            var c = i % 3 == 0 ? Color.White : color;
            particles.Add(x + 3 + Rand(-2, 2), y + 3 + Rand(-2, 2), Rand(-0.7f, 0.7f), Rand(-0.9f, 0.4f), c, (int)Rand(6, 14));
        }
    }

    /// <summary>A short word floating up from a square, the right way up for the player it's for.</summary>
    private void Pop(int player, int square, string text, Color color)
    {
        var (x, y) = TopLeft(square);
        var (lx, ly) = Local(player, x + 3, y + 3);
        pops[player].Add(text, Math.Clamp(lx, 12, 52), Math.Clamp(ly - 6, 6, 50), color, 30);
    }

    private void Banner(string text, Color color, int forSteps, string? sub = null, bool both = true) =>
        banner = (text, color, sub, step + forSteps, both);

    internal static (int X, int Y) TopLeft(int square) => (Origin + Sq.X(square) * Pitch, Origin + Sq.Y(square) * Pitch);

    /// <summary>Screen coordinates as player 2 sees them (turned round), or unchanged for player 1.</summary>
    internal static (int X, int Y) Local(int player, int x, int y) => player == 1 ? (x, y) : (63 - x, 63 - y);

    internal static Color PieceColor(int piece) => P.ColourOf(piece) == P.White ? Gold : Ice;

    /// <summary>In two-player games, player 2's pieces and words face them.</summary>
    private bool FacesPlayer2 => Mode is ChessMode.Classic2P or ChessMode.Rush2P;

    private float Rand(float min, float max) => min + (float)random.NextDouble() * (max - min);

    public void Dispose()
    {
        classicAi?.Cancel();
        GC.SuppressFinalize(this);
    }
}
