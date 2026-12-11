using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Sounds;

namespace Morris;

public enum MorrisMode
{
    /// <summary>Two players, facing each other across the box.</summary>
    Versus,
    /// <summary>Player 1 against the computer.</summary>
    VsComputer,
}

public enum MorrisPhase { Intro, Play, GameEnd, MatchOver }

/// <summary>What the player to move is choosing.</summary>
public enum TurnStep
{
    /// <summary>An empty point to place on, or a man to move.</summary>
    Pick,
    /// <summary>Where the chosen man goes.</summary>
    Target,
    /// <summary>A mill closed: the rival man to take.</summary>
    Take,
}

/// <summary>
/// Nine Men's Morris, neon on black, best of three. Full rules (place nine, slide, fly at three,
/// mills take a man, lose at two or when blocked) with the cabinet's touches:
///   - The cursor only ever stops somewhere useful: empty points while placing, men that can move,
///     where the chosen man can go, the men a mill may take. The stick jumps it to the nearest one
///     that way; Green picks; Red (or Green again) puts a chosen man back.
///   - A 15 second turn fuse. When it burns out the computer finishes the turn for you.
///   - Mills light up along their line and strike the man they take with lightning.
///   - No mill in 50 turns of moving, or a position seen three times, is a draw.
///
/// Player 1 (cyan) sits at the bottom; player 2 (magenta) at the far end, or the computer. Each
/// side's nine men stand in a column at its right: bright in hand, dim on the board, gone when taken.
///
/// Runs in fixed 30-per-second steps timed by a clock, like Runback.
/// </summary>
public partial class MorrisGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;
    public const int WinsNeeded = 2;
    public const int MaxGames = 5;
    public const int QuietTurnsForDraw = 50;

    private const int IntroSteps = 70;
    private const int ClockSteps = 15 * StepsPerSecond;
    private const int PlaceSteps = 11;
    private const int SlideSteps = 8;
    private const int FlySteps = 16;
    private const int RepeatDelay = 9;
    private const int RepeatEvery = 5;
    private const int GameEndSteps = 150;
    private const int MatchOverSteps = 180;

    private readonly MorrisMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly MorrisAi ai;
    private readonly Seat[] seats = { null!, new(), new() };

    private readonly Particles particles = new(gravity: 0.04f);
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly List<Ring> rings = new();
    private readonly List<Lightning> bolts = new();

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int phaseAt;

    private readonly int[] wins = new int[3];
    private readonly int[] cursor = { 0, 22, 1 };
    private readonly bool[] flyAnnounced = new bool[3];
    private readonly Dictionary<ulong, int> seen = new();
    private int selected = -1;
    private int clockLeft;
    private bool autoPlay;
    private int autoAt;
    private MMove? plan;
    private int takeTarget = -1;
    private int endTurnAt = -1;
    private int quietTurns;
    private int lastMillAt = -1;
    private (float X, float Y) millCentre;
    private int winner;
    private string endReason = "";
    private readonly List<int> dissolving = new();

    /// <summary>When each mill last closed, for its flare.</summary>
    private readonly int[] millLit = Enumerable.Repeat(int.MinValue / 2, MorrisBoard.Mills.Length).ToArray();

    // Men in flight: drawn moving, and hidden from the point they're heading for until they land.
    private readonly List<Flight> flights = new();

    private sealed class Flight
    {
        public int Player, To;
        public float FromX, FromY, ToX, ToY, Lift;
        public int Start, Length;
        public Action? OnLand;
    }

    private sealed class Seat
    {
        public bool GreenWas = true, RedWas = true;
        public bool Pick, Back;
        public int Dx, Dy, HeldDx, HeldDy, HeldSteps;
        public string Text = "";
        public Color TextColor = Color.White;
        public int TextUntil;
        public (bool G, bool R)? LightShown;
        public int LightWrittenAt = int.MinValue;
    }

    public MorrisGame(MorrisMode mode = MorrisMode.Versus, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        ai = new MorrisAi(new Random(this.random.Next()));
        Board = new MorrisBoard();
        Phase = MorrisPhase.Intro;
        Active = 1;
        for (var p = 1; p <= 2; p++)
        {
            cursorDraw[p] = PointXY(cursor[p]);
            Say(p, "BEST OF 3", Gold, IntroSteps);
        }
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // Read-only views, for tests and tools.
    public MorrisBoard Board { get; private set; }
    public MorrisPhase Phase { get; private set; }
    public TurnStep Turn { get; private set; }
    public int Active { get; private set; }
    public int Steps => step;
    public int Wins(int player) => wins[player];
    public int Games { get; private set; }
    public int Draws { get; private set; }
    public int TurnsPlayed { get; private set; }
    public int MillsMade { get; private set; }
    public int MenTaken { get; private set; }
    public int AutoTurns { get; private set; }
    public int Blockades { get; private set; }
    public int Flights => flights.Count;
    public int Cursor(int player) => cursor[player];
    public int SelectedPoint => selected;
    public bool IsComputer(int player) => mode == MorrisMode.VsComputer && player == 2;

    public bool CanAct(int player) => Phase == MorrisPhase.Play && Active == player && !IsComputer(player) && !autoPlay &&
                                      flights.Count == 0 && endTurnAt < 0;

    /// <summary>The points the active player's cursor may stop on now.</summary>
    public List<int> Candidates()
    {
        var p = Active;
        return Turn switch
        {
            TurnStep.Pick => Board.Sources(p),
            TurnStep.Target => Board.Destinations(p, selected).Append(selected).ToList(),
            _ => Board.Removable(p),
        };
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    // Player 2 sits at the far end; their stick is turned round so it moves the cursor the way they see it.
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
            seat.Dy = (stick.IsDown() ? 1 : 0) - (stick.IsUp() ? 1 : 0);
            var green = buttons.IsGreenPushed();
            var red = buttons.IsRedPushed();
            if (green && !seat.GreenWas) seat.Pick = true;
            if (red && !seat.RedWas) seat.Back = true;
            seat.GreenWas = green;
            seat.RedWas = red;
        }
        else
        {
            seat.Dx = seat.Dy = 0;
            seat.GreenWas = seat.RedWas = true;   // A press has to start on your turn.
        }

        var lights = (G: act, R: act && Turn == TurnStep.Target);
        if (lights == seat.LightShown && step - seat.LightWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: false, yellow: false);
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
        GlideCursors();
        if (hitStop.Consume()) return;
        flash.Update();
        particles.Update();
        shake.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        foreach (var b in bolts) b.Update();
        bolts.RemoveAll(b => !b.Active);
        StepFlights();
        Ambient();

        switch (Phase)
        {
            case MorrisPhase.Intro:
                if (step - phaseAt >= IntroSteps) StartGame();
                break;
            case MorrisPhase.Play:
                PlayStep();
                break;
            case MorrisPhase.GameEnd:
                GameEndStep();
                break;
            case MorrisPhase.MatchOver:
                if (step - phaseAt < MatchOverSteps - 30 && step % 7 == 0) Firework();
                if (step - phaseAt >= MatchOverSteps && State == GameOverState.None)
                    State = winner == 1 ? GameOverState.Player1Wins : winner == 2 ? GameOverState.Player2Wins : GameOverState.Draw;
                break;
        }
        seats[1].Pick = seats[2].Pick = seats[1].Back = seats[2].Back = false;
    }

    private void SetPhase(MorrisPhase phase)
    {
        Phase = phase;
        phaseAt = step;
    }

    // ---------- Games ----------

    private void StartGame()
    {
        SetPhase(MorrisPhase.Play);
        StartTurn(Games % 2 == 0 ? 1 : 2);
    }

    private void StartTurn(int player)
    {
        Active = player;
        Turn = TurnStep.Pick;
        selected = -1;
        plan = null;
        takeTarget = -1;
        autoPlay = false;
        endTurnAt = -1;
        clockLeft = ClockSteps;
        autoAt = step + (IsComputer(player) ? 22 + random.Next(16) : 0);

        if (Board.Alive(player) < 3) { EndGame(MorrisBoard.Rival(player), "DOWN TO TWO"); return; }
        if (!Board.CanMove(player))
        {
            Blockades++;
            EndGame(MorrisBoard.Rival(player), "BLOCKED IN");
            return;
        }
        var key = Board.Key(player);
        seen[key] = seen.TryGetValue(key, out var n) ? n + 1 : 1;
        if (seen[key] >= 3) { EndGame(0, "REPEATED"); return; }
        if (quietTurns >= QuietTurnsForDraw) { EndGame(0, "NO MILLS"); return; }

        if (Board.Flying(player) && !flyAnnounced[player])
        {
            flyAnnounced[player] = true;
            Say(player, "YOU CAN FLY!", Gold, 50);
            Say(MorrisBoard.Rival(player), IsComputer(player) ? "CPU CAN FLY" : "RIVAL FLIES", Grey, 50);
            for (var q = 0; q < MorrisBoard.Points; q++)
                if (Board[q] == player)
                {
                    var (x, y) = PointXY(q);
                    particles.Burst(x - 2, y - 2, 5, 5, Gold, 8);
                    rings.Add(new Ring(x, y, 0.8f, 7) { Color = Gold, AltColor = PlayerColor(player) });
                }
        }
        SnapCursor();
    }

    private void PlayStep()
    {
        if (flights.Count > 0) return;
        if (endTurnAt >= 0)
        {
            if (step >= endTurnAt) EndTurn();
            return;
        }
        if (IsComputer(Active) || autoPlay)
        {
            AutoStep();
            return;
        }

        var seat = seats[Active];
        clockLeft--;
        if (clockLeft > 0 && clockLeft <= 5 * StepsPerSecond && clockLeft % StepsPerSecond == 0)
            Sfx.Play(clockLeft / StepsPerSecond % 2 == 0 ? Sfx.TickTock : Sfx.Tock, 0.7f);
        if (clockLeft <= 0)
        {
            autoPlay = true;
            AutoTurns++;
            if (Turn == TurnStep.Target) Back();
            autoAt = step + 6;
            Say(Active, "TOO SLOW!", Red, 40);
            shake.Start(6, 1, sidewaysOnly: true);
            return;
        }

        var dx = seat.Dx;
        var dy = seat.Dy;
        if (dx != seat.HeldDx || dy != seat.HeldDy)
        {
            seat.HeldDx = dx;
            seat.HeldDy = dy;
            seat.HeldSteps = 0;
            if (dx != 0 || dy != 0) Nudge(dx, dy);
        }
        else if ((dx != 0 || dy != 0) && ++seat.HeldSteps >= RepeatDelay && (seat.HeldSteps - RepeatDelay) % RepeatEvery == 0) Nudge(dx, dy);

        if (seat.Back && Turn == TurnStep.Target) { Back(); return; }
        if (seat.Pick) Choose(cursor[Active]);
    }

    /// <summary>Acts on a point, as Green does with the cursor on it.</summary>
    private void Choose(int point)
    {
        var p = Active;
        switch (Turn)
        {
            case TurnStep.Pick:
                if (Board.Placing(p))
                {
                    if (Board[point] == 0) Move(MMove.Hand, point);
                    else Sfx.Play(Sfx.Error, 0.7f);
                }
                else if (Board.Sources(p).Contains(point)) Select(point);
                else Sfx.Play(Sfx.Error, 0.7f);
                break;
            case TurnStep.Target:
                if (point == selected) Back();
                else if (Board.Destinations(p, selected).Contains(point)) Move(selected, point);
                else Sfx.Play(Sfx.Error, 0.7f);
                break;
            case TurnStep.Take:
                if (Board.Removable(p).Contains(point)) Take(point);
                else Sfx.Play(Sfx.Error, 0.7f);
                break;
        }
    }

    private void Select(int point)
    {
        selected = point;
        Turn = TurnStep.Target;
        Sfx.Play(Sfx.Click, pitch: IsComputer(Active) ? 0.85f : 1);
        var (x, y) = PointXY(point);
        rings.Add(new Ring(x, y, 0.7f, 5) { Color = Color.White, AltColor = PlayerColor(Active) });
        // Start on the nearest place it can go, so a single slide is a nudge and a press.
        var to = Board.Destinations(Active, point);
        if (to.Count == 1) cursor[Active] = to[0];
    }

    private void Back()
    {
        if (selected >= 0) cursor[Active] = selected;
        selected = -1;
        Turn = TurnStep.Pick;
        Sfx.Play(Sfx.Back, 0.8f);
    }

    // The computer's turn, or a human's once the fuse has burnt out: the cursor glides to each
    // choice in turn, so the other side can follow what's happening.
    private void AutoStep()
    {
        if (step < autoAt) return;
        var p = Active;
        var gap = IsComputer(p) ? 12 : 7;
        switch (Turn)
        {
            case TurnStep.Pick:
            {
                if (plan == null)
                {
                    ai.Noise = IsComputer(p) ? 10 : 0;
                    plan = ai.Best(Board, p);
                }
                var m = plan.Value;
                var first = m.IsPlace ? m.To : m.From;
                if (cursor[p] != first) { cursor[p] = first; autoAt = step + gap; return; }
                if (m.IsPlace) Move(MMove.Hand, m.To);
                else { Select(m.From); cursor[p] = m.From; autoAt = step + gap / 2; }
                break;
            }
            case TurnStep.Target:
            {
                var m = plan!.Value;
                if (cursor[p] != m.To) { cursor[p] = m.To; autoAt = step + gap; return; }
                Move(m.From, m.To);
                break;
            }
            case TurnStep.Take:
            {
                if (takeTarget < 0)
                {
                    var removable = Board.Removable(p);
                    takeTarget = plan is { Takes: true } pm && removable.Contains(pm.Remove) ? pm.Remove : ai.BestTake(Board, p);
                }
                if (cursor[p] != takeTarget) { cursor[p] = takeTarget; autoAt = step + gap + 4; return; }
                Take(takeTarget);
                break;
            }
        }
    }

    private void Move(int from, int to)
    {
        var p = Active;
        var slot = Board.InHand(p) - 1;
        var mills = Board.Step(p, from, to);
        var placing = from == MMove.Hand;
        var flying = !placing && Board.Flying(p) && !MorrisBoard.Adjacent[from].Contains(to);
        var (fx, fy) = placing ? SlotXY(p, slot) : PointXY(from);
        var (tx, ty) = PointXY(to);
        selected = -1;
        if (flying) Sfx.Play(Sfx.Teleport, 0.7f);
        else if (!placing) Sfx.Play(Sfx.Scrape, 1.2f);
        flights.Add(new Flight
        {
            Player = p, To = to, FromX = fx, FromY = fy, ToX = tx, ToY = ty, Start = step,
            Length = placing ? PlaceSteps : flying ? FlySteps : SlideSteps,
            Lift = placing ? 7 : flying ? 10 : 0,
            OnLand = () => Landed(p, to, mills, flying),
        });
        if (!placing) particles.Add(fx, fy, 0, -0.2f, Dim(PlayerColor(p), 0.5f), 8);
        if (flying)
            for (var i = 0; i < 6; i++) particles.Add(fx, fy, (float)(random.NextDouble() - 0.5), (float)(random.NextDouble() - 0.9), Gold, 12);
    }

    private void Landed(int p, int to, int mills, bool flew)
    {
        TurnsPlayed++;
        Sfx.Play(Sfx.Place, pitch: IsComputer(p) ? 0.85f : 1);
        var (x, y) = PointXY(to);
        rings.Add(new Ring(x, y, 0.9f, 5) { Color = Dim(PlayerColor(p), 0.9f), AltColor = Dim(PlayerColor(p), 0.35f) });
        particles.Add(x - 2, y + 2, -0.35f, 0, Dim(PlayerColor(p), 0.5f), 6);
        particles.Add(x + 2, y + 2, 0.35f, 0, Dim(PlayerColor(p), 0.5f), 6);
        if (flew) particles.Burst(x - 2, y - 2, 5, 5, Gold, 6);

        if (mills == 0)
        {
            if (!Board.Placing(1) && !Board.Placing(2)) quietTurns++;
            endTurnAt = step + 3;
            return;
        }
        MillsMade++;
        lastMillAt = step;
        Sfx.Play(MorrisSounds.Mill);
        var lines = MorrisBoard.MillsAt[to].Where(Board.IsMill).ToList();
        float cx = 0, cy = 0;
        foreach (var m in lines)
        {
            millLit[m] = step;
            var pts = MorrisBoard.Mills[m].Select(q => { var (qx, qy) = PointXY(q); return new PointF(qx, qy); }).ToList();
            bolts.Add(new Lightning(pts, random.Next()) { GlowColor = PlayerColor(p), Life = 16, Forks = 2 });
            foreach (var pt in pts) particles.Burst(pt.X - 2, pt.Y - 2, 5, 5, Brighten(PlayerColor(p)), 5);
            cx += pts[1].X;
            cy += pts[1].Y;
        }
        millCentre = (cx / lines.Count, cy / lines.Count);
        rings.Add(new Ring(millCentre.X, millCentre.Y, 1.4f, 20) { Color = PlayerColor(p), AltColor = Color.White });
        shake.Start(8, 1);
        hitStop.Trigger(4);
        flash.Start(2, Dim(PlayerColor(p), 0.22f));
        Say(p, mills > 1 ? "DOUBLE MILL!" : "MILL!", PlayerColor(p), 30);
        Say(MorrisBoard.Rival(p), IsComputer(p) ? "CPU MILL!" : "RIVAL MILL!", Red, 45);

        if (Board.Removable(p).Count == 0) { endTurnAt = step + 10; return; }
        Turn = TurnStep.Take;
        takeTarget = -1;
        autoAt = Math.Max(autoAt, step + (IsComputer(p) ? 14 : 8));
        SnapCursor();
    }

    private void Take(int point)
    {
        var p = Active;
        var r = MorrisBoard.Rival(p);
        var (x, y) = PointXY(point);
        Board.Take(point);
        MenTaken++;
        Sfx.Play(MorrisSounds.Take);
        if (Board.Alive(r) == 3) Sfx.Play(Sfx.PowerUp, 0.6f);
        quietTurns = 0;
        var lostSlot = Board.Alive(r);   // The column empties from the top as men are lost.
        bolts.Add(new Lightning(millCentre.X, millCentre.Y, x, y, random.Next()) { GlowColor = PlayerColor(p), Life = 12, Forks = 3 });
        ShatterMan(point, r);
        rings.Add(new Ring(x, y, 1.3f, 14) { Color = Red, AltColor = PlayerColor(r) });
        var (sx, sy) = SlotXY(r, Math.Clamp(lostSlot, 0, MorrisBoard.Men - 1));
        particles.Fling(x, y, sx, sy, Dim(PlayerColor(r), 0.8f), 5, spread: 1.5f, altColor: Red);
        shake.Start(10, 1);
        hitStop.Trigger(5);
        flash.Start(2, Dim(Red, 0.25f));
        Say(p, $"TAKEN! {Board.Alive(r)} LEFT", PlayerColor(p), 40);
        Say(r, Board.Alive(r) == 3 ? "3 LEFT: FLY!" : "LOST A MAN", Red, 40);
        endTurnAt = step + 14;
    }

    private void ShatterMan(int point, int owner)
    {
        var (x, y) = PointXY(point);
        var c = PlayerColor(owner);
        particles.Shatter((int)x - 2, (int)y - 2, 5, 5, c);
        particles.Shatter((int)x - 1, (int)y - 1, 3, 3, Color.White);
    }

    private void EndTurn()
    {
        endTurnAt = -1;
        StartTurn(MorrisBoard.Rival(Active));
    }

    // ---------- Ending ----------

    private void EndGame(int who, string reason)
    {
        winner = who;
        endReason = reason;
        Games++;
        selected = -1;
        SetPhase(MorrisPhase.GameEnd);
        dissolving.Clear();
        if (who == 0)
        {
            Draws++;
            Say(1, $"DRAW: {reason}", Grey, GameEndSteps);
            Say(2, $"DRAW: {reason}", Grey, GameEndSteps);
            flash.Start(2, Dim(Grey, 0.3f));
            return;
        }
        wins[who]++;
        var loser = MorrisBoard.Rival(who);
        for (var q = 0; q < MorrisBoard.Points; q++) if (Board[q] == loser) dissolving.Add(q);
        dissolving.Sort((a, b) => Dist(a, cursor[who]).CompareTo(Dist(b, cursor[who])));
        flash.Start(3, Dim(PlayerColor(who), 0.3f));
        shake.Start(12, 1);
        Say(who, IsComputer(who) ? "CPU WINS" : "GAME WON!", PlayerColor(who), 60);
        Say(loser, reason, Red, 60);
    }

    private float Dist(int a, int b)
    {
        var (ax, ay) = PointXY(a);
        var (bx, by) = PointXY(b);
        return MathF.Abs(ax - bx) + MathF.Abs(ay - by);
    }

    private void GameEndStep()
    {
        var t = step - phaseAt;
        // The loser's men burst one by one, nearest the winning move first.
        if (t >= 20 && t % 6 == 2 && dissolving.Count > 0)
        {
            var q = dissolving[0];
            dissolving.RemoveAt(0);
            ShatterMan(q, Board[q]);
            Board.Take(q);
            shake.Start(3, 1);
        }
        if (t == 70 && winner != 0)
        {
            var (x, y) = PipXY(winner, wins[winner] - 1);
            rings.Add(new Ring(x, y, 1.0f, 12) { Color = PlayerColor(winner), AltColor = Gold });
            Say(1, ScoreLine(1), Gold, 80);
            Say(2, ScoreLine(2), Gold, 80);
        }
        if (t < GameEndSteps) return;

        var leader = wins[1] > wins[2] ? 1 : wins[2] > wins[1] ? 2 : 0;
        if (wins[1] >= WinsNeeded || wins[2] >= WinsNeeded || Games >= MaxGames)
        {
            winner = leader;
            SetPhase(MorrisPhase.MatchOver);
            for (var p = 1; p <= 2; p++)
            {
                string text;
                if (leader == 0) text = "MATCH DRAWN";
                else if (p == leader) text = IsComputer(p) ? "CPU WINS" : "MATCH WON!";
                else text = IsComputer(leader) ? "CPU WINS" : "MATCH LOST";
                Say(p, text, leader == 0 ? Grey : p == leader ? PlayerColor(p) : Grey, MatchOverSteps + 60);
            }
            return;
        }
        NewBoard();
    }

    private string ScoreLine(int p)
    {
        var r = MorrisBoard.Rival(p);
        return $"{(p == 1 || !IsComputer(p) ? "YOU" : "CPU")} {wins[p]} - {wins[r]} {(IsComputer(r) ? "CPU" : IsComputer(p) ? "YOU" : "THEM")}";
    }

    private void NewBoard()
    {
        Board = new MorrisBoard();
        seen.Clear();
        quietTurns = 0;
        flyAnnounced[1] = flyAnnounced[2] = false;
        Array.Fill(millLit, int.MinValue / 2);
        igniteAt = step;
        packets.Clear();
        SetPhase(MorrisPhase.Intro);
        phaseAt = step - IntroSteps + 45;
        var starter = Games % 2 == 0 ? 1 : 2;
        for (var p = 1; p <= 2; p++)
            Say(p, p == starter ? IsComputer(p) ? "CPU STARTS" : "YOU START" : IsComputer(starter) ? "CPU STARTS" : "RIVAL STARTS", p == starter ? PlayerColor(p) : Grey, 45);
    }

    private void Firework()
    {
        var c = winner == 0 ? Grey : PlayerColor(winner);
        float x = 10 + random.Next(44), y = 10 + random.Next(44);
        for (var i = 0; i < 14; i++)
        {
            var a = i * MathF.PI * 2 / 14;
            particles.Add(x, y, MathF.Cos(a) * 0.8f, MathF.Sin(a) * 0.8f, i % 3 == 0 ? Gold : c, 18);
        }
    }

    // ---------- Flights ----------

    private void StepFlights()
    {
        for (var i = flights.Count - 1; i >= 0; i--)
        {
            var f = flights[i];
            if (step - f.Start < f.Length) continue;
            flights.RemoveAt(i);
            f.OnLand?.Invoke();
        }
    }

    // ---------- Cursor ----------

    private readonly (float X, float Y)[] cursorDraw = new (float, float)[3];

    private void GlideCursors()
    {
        for (var p = 1; p <= 2; p++)
        {
            var (tx, ty) = PointXY(cursor[p]);
            var (x, y) = cursorDraw[p];
            cursorDraw[p] = (x + (tx - x) * 0.45f, y + (ty - y) * 0.45f);
        }
    }

    /// <summary>Puts the cursor on a choice it may stop on, the nearest to where it was.</summary>
    private void SnapCursor()
    {
        var c = Candidates();
        if (c.Count == 0 || c.Contains(cursor[Active])) return;
        var from = cursor[Active];
        cursor[Active] = c.OrderBy(q => Dist(q, from)).First();
    }

    // Jumps to the nearest choice in the stick's direction: straight ahead counts for more than off to the side.
    private void Nudge(int dx, int dy)
    {
        var p = Active;
        var len = MathF.Sqrt(dx * dx + dy * dy);
        float ux = dx / len, uy = dy / len;
        var (x, y) = PointXY(cursor[p]);
        var best = -1;
        var bestScore = float.MaxValue;
        foreach (var q in Candidates())
        {
            if (q == cursor[p]) continue;
            var (qx, qy) = PointXY(q);
            float vx = qx - x, vy = qy - y;
            var along = vx * ux + vy * uy;
            if (along <= 0.5f) continue;
            var side = MathF.Abs(vx * uy - vy * ux);
            var score = along + 2.5f * side + (side > along * 1.5f ? 100 : 0);
            if (score < bestScore) { bestScore = score; best = q; }
        }
        if (best < 0) return;
        cursor[p] = best;
        Sfx.Play(Sfx.Tick, 0.6f);
        var (bx, by) = PointXY(best);
        particles.Add(bx, by, 0, -0.25f, Dim(CursorColor(p), 0.5f), 5);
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
