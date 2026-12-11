using System.Diagnostics;
using Core;
using Core.Sounds;
using static Fingerboard.Table;

namespace Fingerboard;

public enum FingerboardMode
{
    /// <summary>Turn-based, player 1 against the computer, which plays from the far end.</summary>
    VsComputer,
    /// <summary>Turn-based, two players at opposite ends.</summary>
    Versus,
    /// <summary>Real time: both players flick whenever their striker is home, 60-second rounds.</summary>
    Rush,
    /// <summary>One player, hand-made trick-shot puzzles with a set number of flicks each.</summary>
    Tricks,
}

public enum Phase { Pick, Count, Play, Round, Match, Fail }

public enum StrikerState { Home, Out, Back, Lock }

/// <summary>What a seat is pressing this step, in its own view: left and right slide, the turn keys swing the aim.</summary>
public struct Pad
{
    public bool Left, Right, TurnLeft, TurnRight, Green, Red, Blue;
}

/// <summary>One seat's striker controls and state. Seat 0 is player 1 at the bottom; seat 1 sits opposite.</summary>
public sealed class Player
{
    public StrikerState St = StrikerState.Home;
    public double X = Mid, Ang, Pow;
    public int Charge = -1, Cool = 30, Hold, HDir, Slide, SDir, T, Flick, Combo, ComboFlick = -1;
}

/// <summary>
/// Fingerboard: arcade carrom on the 64x64 board. Flick your striker from your baseline to sink
/// coins of your colour into the corner pockets. The turn-based game is the main one (sink your
/// own coin or the queen to shoot again); Rush plays the same board in real time; Trick Shots are
/// solo puzzles. Ported from the proposal prototype: 60 game steps a second, 240 physics steps.
/// </summary>
public partial class FingerboardGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 60;
    private const double StepMs = 1000.0 / StepsPerSecond;
    public const int Meter = 36;
    public const double Arc = 85 * Math.PI / 180;
    public const int RoundSteps = 60 * 60, HotSteps = 15 * 60, Respawn = 150, QueenRespawn = 300, LockSteps = 150, ShotSteps = 15 * 60;
    /// <summary>A board in the turn-based game ends after this many flicks even if nobody clears.</summary>
    public const int MaxBoardFlicks = 90;
    public const int RoundsToWin = 2;
    public static readonly string[] LevelNames = { "", "EASY", "CLUB", "SHARP" };

    private readonly FingerboardMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly bool[] computer = new bool[2];
    private double lastMs = double.NaN, accumulatedMs;

    private readonly List<Disc> discs = new();
    private Player[] players = Array.Empty<Player>();
    private readonly Pad[] held = new Pad[2], prev = new Pad[2];
    private readonly (bool, bool, bool, bool)?[] lightShown = new (bool, bool, bool, bool)?[2];
    private readonly int[] lightAt = new int[2];

    private int tick, t, roundN, flickN, pick = 1, pickHeld;
    private readonly int[] wins = new int[2], score = new int[2];
    private readonly List<(int Id, int T)> respawn = new();
    private int hot, hotT, hotFx, clock, otT, boardFlicks, turn, winner, left, puzzle;
    private bool ot, flicked, foul;
    private readonly List<(Kind Kind, int By)> turnPots = new();
    private int lastLock;

    public GameOverState State { get; private set; }
    public FingerboardMode Mode => mode;
    public Phase Phase { get; private set; }
    private readonly int[] levels = { 2, 2 };
    /// <summary>The computer's level: 1 easy, 2 club, 3 sharp, 4 perfect.</summary>
    public int Level
    {
        get => levels[1];
        private set => levels[0] = levels[1] = value;
    }

    /// <summary>For tests: one seat's computer plays at its own level.</summary>
    public void SetSeatLevel(int seat, int level) => levels[seat] = level;
    public int Steps => tick;
    public int Turn => turn;
    public int RoundNumber => roundN;
    public int Wins(int seat) => wins[seat];
    public int Score(int seat) => score[seat];
    public int Winner => winner;
    public int Puzzle => puzzle;
    public int FlicksLeft => left;
    public int Solved { get; private set; }
    public IReadOnlyList<Disc> Discs => discs;
    public IReadOnlyList<Player> Players => players;
    public bool IsComputer(int seat) => computer[seat];
    public readonly Stats Stats = new();

    private bool Turns => mode is FingerboardMode.VsComputer or FingerboardMode.Versus;
    private bool Tricks => mode == FingerboardMode.Tricks;
    private bool Live => Phase == Phase.Play;

    /// <param name="level">1 easy, 2 club, 3 sharp, 4 perfect. Against the computer with none given, a picker asks.</param>
    /// <param name="autoplay">The computer plays every seat (for tests).</param>
    public FingerboardGame(FingerboardMode mode = FingerboardMode.Versus, int? level = null, Func<double>? clockMs = null,
        Random? random = null, bool autoplay = false, int puzzle = 0)
    {
        this.mode = mode;
        this.random = random ?? new Random();
        if (clockMs == null)
        {
            var watch = Stopwatch.StartNew();
            clockMs = () => watch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        this.puzzle = puzzle;
        computer[1] = mode == FingerboardMode.VsComputer;
        if (autoplay) computer[0] = computer[1] = true;
        if (Tricks) computer[1] = false;
        Level = level ?? 2;
        // The menu starts a game with Green, so a Green still held counts as already down.
        prev[0].Green = prev[1].Green = held[0].Green = held[1].Green = true;
        if (Tricks) NewPuzzle();
        else if (mode == FingerboardMode.VsComputer && level == null && !autoplay)
        {
            SetUpPlayers();
            Rack();
            Phase = Phase.Pick;
        }
        else NewRound();
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => ReadSeat(0, console);

    // Player 2 sits opposite and reads their stick in their own view; the rules turn it round.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (!Tricks) ReadSeat(1, console);
    }

    private bool Active(int seat) => !computer[seat] && (Phase == Phase.Pick ? seat == 0 : seat < players.Length && (!Turns || turn == seat || Phase != Phase.Play));

    private void ReadSeat(int seat, IPlayerConsole console)
    {
        if (Active(seat))
        {
            var stick = console.ReadJoystick();
            var buttons = console.ReadButtons();
            held[seat] = new Pad
            {
                Left = stick.IsLeft(), Right = stick.IsRight(), TurnLeft = stick.IsUp(), TurnRight = stick.IsDown(),
                Green = buttons.IsGreenPushed(), Red = buttons.IsRedPushed(), Blue = buttons.IsBluePushed(),
            };
        }
        else held[seat] = new Pad { Green = held[seat].Green };

        var light = LightsFor(seat);
        if (light == lightShown[seat] && tick - lightAt[seat] < StepsPerSecond / 2) return;
        console.LightButtons(red: light.Item1, green: light.Item2, blue: light.Item3, yellow: light.Item4);
        lightShown[seat] = light;
        lightAt[seat] = tick;
    }

    /// <summary>Green when this seat can flick (blinking while it charges); Red and Blue for hint and skip in Trick Shots.</summary>
    internal (bool Red, bool Green, bool Blue, bool Yellow) LightsFor(int seat)
    {
        if (computer[seat] || seat >= players.Length) return (false, false, false, false);
        if (Phase == Phase.Pick) return (false, seat == 0, false, false);
        if (Phase == Phase.Round && Tricks) return (false, true, false, false);
        var P = players[seat];
        var myTurn = !Turns || turn == seat;
        var ready = Live && myTurn && P.St == StrikerState.Home && P.Cool <= 0 && (!Turns || !flicked) && (!Tricks || left > 0);
        var green = P.Charge >= 0 ? tick / 8 % 2 == 0 : ready;
        return (Tricks && Live && hint == null, green, Tricks && Live, false);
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
        for (var i = 0; i < Math.Min(steps, 4); i++) Tick();
    }

    /// <summary>One fixed 1/60 s step. Update calls this from the clock; tests call it directly.</summary>
    public void Tick()
    {
        tick++;
        if (msg != null && --msg.N <= 0) msg = null;
        foreach (var b in discs) if (b.Fall > 0) b.Fall--;
        UpdateEffects();

        var ins = new Pad[2];
        var press = new Pad[2];
        for (var s = 0; s < 2; s++)
        {
            ins[s] = computer[s] && s < players.Length ? Bot(s) : held[s];
            press[s] = new Pad { Green = ins[s].Green && !prev[s].Green, Red = ins[s].Red && !prev[s].Red, Blue = ins[s].Blue && !prev[s].Blue };
            prev[s] = ins[s];
        }

        switch (Phase)
        {
            case Phase.Pick:
                PickStep(ins[0], press[0]);
                return;
            case Phase.Count:
                if (--t <= 0)
                {
                    Phase = Phase.Play;
                    if (!Tricks) Say("GO", Palette.Go, 0, 30);
                }
                break;
            case Phase.Round:
                t++;
                if (!Tricks && t > 200) NewRound();
                else if (Tricks && t > 30 && (press[0].Green || t > 600)) NextPuzzle();
                break;
            case Phase.Match:
                if (++t > 240 && State == GameOverState.None) State = Outcome();
                break;
            case Phase.Fail:
                if (++t > 110) NewPuzzle();
                break;
        }

        var hits = new List<Hit>();
        var pots = new List<Pot>();
        for (var i = 0; i < SubSteps; i++) Table.Step(discs, hits, pots);
        var knocks = 0;
        foreach (var h in hits)
        {
            HitSparks(h);
            if (knocks++ < 2) Sfx.PlayVaried(FingerboardSounds.Clack, Math.Clamp((float)(h.Speed / 120), 0.25f, 1f));
        }
        foreach (var p in pots) Potted(discs[p.Id], p.Pocket);
        foreach (var b in discs)
        {
            if (b.In && !b.Fixed && Math.Sqrt(b.Vx * b.Vx + b.Vy * b.Vy) > 30)
            {
                b.Trail.Insert(0, (b.X, b.Y));
                if (b.Trail.Count > 6) b.Trail.RemoveAt(6);
            }
            else if (b.Trail.Count > 0) b.Trail.RemoveAt(b.Trail.Count - 1);
        }

        for (var s = 0; s < players.Length; s++) PlayerStep(s, ins[s], press[s].Green, Live || Phase == Phase.Count);
        if (Tricks)
        {
            TricksCheck(press[0]);
            if (hint is { Want: true }) Hint();
            return;
        }
        if (!Live) return;

        for (var i = 0; i < respawn.Count; i++)
        {
            var r = respawn[i];
            respawn[i] = (r.Id, r.T - 1);
            if (r.T - 1 > 0) continue;
            var b = discs[r.Id];
            var (x, y) = FreeSpot(Mid, Mid, b.R);
            b.In = true;
            b.X = x; b.Y = y; b.Vx = b.Vy = 0; b.By = -1; b.Flick = 0;
            b.Trail.Clear();
            fx.Add(new Fx(FxKind.Spawn, b.X, b.Y, 14, Palette.Of(b)));
        }
        respawn.RemoveAll(r => r.T <= 0);
        // Coins resting behind a baseline for 4 s dissolve and come back in the middle.
        foreach (var b in discs)
        {
            if (b.In && b.Kind != Kind.Striker && b.Vx == 0 && b.Vy == 0 && (b.Y > Baseline[0] + StrikerR || b.Y < Baseline[1] - StrikerR))
            {
                if (++b.Rest <= 240) continue;
                b.In = false;
                b.Rest = 0;
                b.Fall = 0;
                fx.Add(new Fx(FxKind.Spawn, b.X, b.Y, 12, Palette.Of(b)) { Out = true });
                respawn.Add((b.Id, 40));
            }
            else b.Rest = 0;
        }

        if (Turns)
        {
            TurnsStep();
            return;
        }
        if (--hotT <= 0)
        {
            MoveHot();
            hotT = HotSteps;
        }
        if (hotFx > 0) hotFx--;
        if (ot && --otT <= 0)
        {
            Phase = Phase.Round;
            t = 0;
            winner = -1;
            Stats.Rounds.Add((score[0], score[1], true));
            Stats.Draws++;
            return;
        }
        if (!ot && --clock <= 0)
        {
            if (score[0] == score[1])
            {
                ot = true;
                otT = 30 * 60;
                Stats.Overtimes++;
                Say("OVERTIME", Palette.Hot, 0, 90);
                Sfx.Play(Sfx.Warning, 0.6f);
            }
            else EndRound();
        }
    }

    private GameOverState Outcome()
    {
        if (Tricks) return GameOverState.EndOfGame;
        return winner == 0 ? GameOverState.Player1Wins : GameOverState.Player2Wins;
    }

    // ---------- Level picker ----------

    private void PickStep(Pad pad, Pad press)
    {
        var d = (pad.TurnRight || pad.Right ? 1 : 0) - (pad.TurnLeft || pad.Left ? 1 : 0);
        if (d != 0 && pickHeld == 0)
        {
            var was = pick;
            pick = Math.Clamp(pick + d, 0, 2);
            if (pick != was) Sfx.Play(Sfx.Tick, 0.6f);
        }
        pickHeld = d;
        if (!press.Green) return;
        Sfx.Play(Sfx.Select);
        Level = pick + 1;
        roundN = 0;
        NewRound();
    }

    public int PickIndex => pick;

    // ---------- Setup ----------

    private Disc Body(Kind k, double x, double y, int seat = -1)
    {
        var striker = k == Kind.Striker;
        var b = new Disc
        {
            Id = discs.Count, Kind = k, X = x, Y = y, R = striker ? StrikerR : CoinR, M = striker ? StrikerM : CoinM,
            Fixed = striker, Seat = seat,
        };
        discs.Add(b);
        return b;
    }

    private void Rack()
    {
        Body(Kind.Queen, Mid, Mid);
        var s = 2 * CoinR + 0.08;
        for (var i = 0; i < 6; i++)
        {
            var a = i * Math.PI / 3 + Math.PI / 6;
            Body(i % 2 == 1 ? Kind.Orange : Kind.Cyan, Mid + Math.Cos(a) * s, Mid + Math.Sin(a) * s);
        }
        for (var i = 0; i < 6; i++)
        {
            double a = i * Math.PI / 3, rr = s * Math.Sqrt(3);
            Body(i % 2 == 1 ? Kind.Cyan : Kind.Orange, Mid + Math.Cos(a) * rr, Mid + Math.Sin(a) * rr);
        }
    }

    private void SetUpPlayers()
    {
        var n = Tricks ? 1 : 2;
        discs.Clear();
        players = new Player[n];
        for (var s = 0; s < n; s++)
        {
            Body(Kind.Striker, Mid, Baseline[s], s);
            players[s] = new Player { Ang = Forward(s) };
        }
        ai[0] = ai[1] = null;
    }

    private void NewRound()
    {
        SetUpPlayers();
        Rack();
        roundN++;
        Phase = Phase.Count;
        t = 120;
        score[0] = score[1] = 0;
        respawn.Clear();
        hot = 0;
        for (var i = 0; i < 4; i++) hot = (hot + 1 + random.Next(3)) % 4;
        hotT = HotSteps;
        hotFx = 0;
        clock = RoundSteps;
        ot = false;
        boardFlicks = 0;
        if (!Turns) return;
        turn = (roundN - 1) % 2;
        clock = ShotSteps;
        flicked = false;
        turnPots.Clear();
        foul = false;
        t = 80;
        discs[1 - turn].In = false;
        Say($"P{turn + 1} BREAKS", Palette.Striker[turn], turn, 80);
    }

    private void NewPuzzle()
    {
        SetUpPlayers();
        var pz = Puzzles.All[puzzle];
        foreach (var (k, x, y) in pz.Pieces) Body(k, x, y);
        Phase = Phase.Count;
        t = 70;
        left = pz.Par;
        lastLock = Stats.StrikerPots[0];
        hint = null;
        respawn.Clear();
        hot = -1;
        score[0] = score[1] = 0;
        clock = 0;
        Say(pz.Name, Palette.Title, 0, 70);
    }

    private void NextPuzzle()
    {
        if (puzzle + 1 >= Puzzles.All.Length)
        {
            Phase = Phase.Match;
            t = 0;
            Say($"{Solved}/{Puzzles.All.Length} DONE", Palette.Go, 0, 600);
            return;
        }
        puzzle++;
        NewPuzzle();
    }

    private (double X, double Y) FreeSpot(double x0, double y0, double r)
    {
        for (var rr = 0.0; rr < 22; rr += 0.5)
        for (var a = 0; a < 16; a++)
        {
            double x = x0 + Math.Cos(a * Math.PI / 8) * rr, y = y0 + Math.Sin(a * Math.PI / 8) * rr;
            if (discs.All(b => !b.In || (b.X - x) * (b.X - x) + (b.Y - y) * (b.Y - y) >= (b.R + r + 0.1) * (b.R + r + 0.1))) return (x, y);
            if (rr == 0) break;
        }
        return (x0, y0);
    }

    private bool ClearAt(int s, double x)
    {
        var y = Baseline[s];
        foreach (var b in discs)
            if (b.In && b.Id != s && (b.X - x) * (b.X - x) + (b.Y - y) * (b.Y - y) < (b.R + StrikerR) * (b.R + StrikerR)) return false;
        return true;
    }

    // ---------- Turn-based rules: sink your own coin (or the queen) to shoot again ----------

    private void TurnsStep()
    {
        var s = turn;
        var P = players[s];
        if (hotFx > 0) hotFx--;
        if (!flicked)
        {
            if (P.St == StrikerState.Home && P.Charge < 0 && --clock <= 0)
            {
                Say("TIME", Palette.Bad, s, 60);
                Stats.Timeouts++;
                PassTurn();
            }
            else if (!computer[s] && P.St == StrikerState.Home && P.Charge < 0 && clock <= 5 * StepsPerSecond && clock % StepsPerSecond == 0)
                Sfx.Play(clock / StepsPerSecond % 2 == 0 ? Sfx.TickTock : Sfx.Tock, 0.7f);
            return;
        }
        if (P.St != StrikerState.Home || AnyMoving(discs) || discs.Any(b => b.Fall > 0) || respawn.Count > 0) return;
        var own = s == 0 ? Kind.Cyan : Kind.Orange;
        if (foul)
        {
            score[s] = Math.Max(0, score[s] - 1);
            Stats.Fouls++;
            Say("FOUL -1", Palette.Bad, s, 70);
        }
        foreach (var c in new[] { Kind.Cyan, Kind.Orange })
        {
            if (discs.Any(b => b.In && b.Kind == c)) continue;
            var o = c == Kind.Cyan ? 0 : 1;
            score[o] += 3;
            foreach (var b in discs)
            {
                if (!b.In || b.Kind == Kind.Striker) continue;
                for (var i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4 + random.NextDouble(), v = 0.5 + random.NextDouble() * 0.6;
                    sparks.Add(new Spark(b.X, b.Y, Math.Cos(a) * v, Math.Sin(a) * v, 14 + random.Next(8), Palette.Of(b)));
                }
                b.In = false;
                b.Fall = 12;
                b.FallX = b.X;
                b.FallY = b.Y;
            }
            fx.Add(new Fx(FxKind.Flash, 0, 0, 22, Palette.Of(c)));
            Say("CLEAR +3", Palette.Striker[o], o, 120);
            Stats.Clears++;
            EndRound(o);
            return;
        }
        if (boardFlicks > MaxBoardFlicks)
        {
            EndRound(1 - s);
            return;
        }
        var again = !foul && turnPots.Any(e => e.Kind == own || e.Kind == Kind.Queen && e.By == s);
        if (again)
        {
            if (msg == null) Say("AGAIN", Palette.Go, s, 45);
            flicked = false;
            turnPots.Clear();
            clock = ShotSteps;
            ai[s] = null;
            return;
        }
        PassTurn();
    }

    private void PassTurn()
    {
        int o = turn, s = 1 - o;
        discs[o].In = false;
        Sfx.Play(Sfx.Swish, 0.6f);
        players[o].Charge = -1;
        turn = s;
        flicked = false;
        turnPots.Clear();
        foul = false;
        clock = ShotSteps;
        ai[0] = ai[1] = null;
        MoveHot();
        fx.Add(new Fx(FxKind.Sweep, 0, 0, 26, Palette.Striker[s]) { From = o });
        Home(s);
    }

    private void MoveHot()
    {
        var old = hot;
        while (hot == old) hot = random.Next(4);
        hotFx = 24;
    }

    private void EndRound(int? tieWinner = null)
    {
        var w = score[0] > score[1] ? 0 : score[1] > score[0] ? 1 : tieWinner ?? 1;
        wins[w]++;
        winner = w;
        t = 0;
        Stats.Rounds.Add((score[0], score[1], false));
        Phase = wins[w] >= RoundsToWin ? Phase.Match : Phase.Round;
        foreach (var P in players) P.Charge = -1;
    }

    // ---------- A seat's striker ----------

    private void PlayerStep(int s, Pad I, bool greenPress, bool control)
    {
        if (Turns && turn != s) return;
        var P = players[s];
        var S = discs[s];
        var side = s == 0 ? 1 : -1;
        if (P.Cool > 0) P.Cool--;
        if (control)
        {
            // Sliding is always allowed, so in Rush you can line up the next shot while the striker is out.
            var dir = (I.Right ? 1 : 0) - (I.Left ? 1 : 0);
            P.Slide = dir != 0 && dir == P.SDir ? P.Slide + 1 : 0;
            P.SDir = dir;
            if (dir != 0) P.X = Math.Clamp(P.X + dir * side * (P.Slide > 15 ? 0.8 : 0.45), SlideMin, SlideMax);
            var rd = (I.TurnRight ? 1 : 0) - (I.TurnLeft ? 1 : 0);
            P.Hold = rd != 0 && rd == P.HDir ? P.Hold + 1 : 0;
            P.HDir = rd;
            if (rd != 0) P.Ang = Forward(s) + Math.Clamp(Wrap(P.Ang + rd * (P.Hold > 8 ? 2.5 : 0.4) * Math.PI / 180 - Forward(s)), -Arc, Arc);
        }
        if (P.St == StrikerState.Home)
        {
            S.X = P.X;
            S.Y = Baseline[s];
            // The striker shoves resting coins aside as it slides.
            foreach (var b in discs)
            {
                if (!b.In || b.Id == s) continue;
                double dx = b.X - S.X, dy = b.Y - S.Y, d = Math.Sqrt(dx * dx + dy * dy), rr = b.R + StrikerR;
                if (d >= rr) continue;
                double nx = d > 0 ? dx / d : 0, ny = d > 0 ? dy / d : s == 1 ? 1 : -1;
                b.X = S.X + nx * (rr + 0.05);
                b.Y = S.Y + ny * (rr + 0.05);
                if (b.Vx == 0 && b.Vy == 0)
                {
                    b.Vx = nx * 6;
                    b.Vy = ny * 6;
                }
            }
            if (P.Charge >= 0)
            {
                P.Charge++;
                var ph = P.Charge % (2 * Meter);
                P.Pow = ph < Meter ? ph / (double)Meter : 2 - ph / (double)Meter;
                if (!I.Green) Flick(s, Math.Max(0.04, P.Pow));
            }
            else if (control && Live && I.Green && greenPress && P.Cool <= 0 && (!Tricks || left > 0) && (!Turns || !flicked))
            {
                P.Charge = 0;
                P.Pow = 0;
            }
            return;
        }
        P.T++;
        if (P.St == StrikerState.Out)
        {
            if (!S.In)
            {
                P.St = StrikerState.Lock;
                P.T = 0;
                Stats.StrikerPots[s]++;
                return;
            }
            if (S.Vx == 0 && S.Vy == 0 || P.T > 200)
            {
                P.St = StrikerState.Back;
                P.T = 0;
                S.In = false;
                S.Fall = 0;
                fx.Add(new Fx(FxKind.Spawn, S.X, S.Y, 10, Palette.Striker[s]) { Out = true });
            }
            return;
        }
        if (P.St == StrikerState.Back && P.T > 16 || P.St == StrikerState.Lock && P.T > (Turns ? 40 : LockSteps)) Home(s);
    }

    private void Home(int s)
    {
        var S = discs[s];
        var P = players[s];
        var x = P.X;
        for (var d = 0; d < 80 && !ClearAt(s, x); d++)
            x = Math.Clamp(P.X + (d % 2 == 1 ? 1 : -1) * Math.Ceiling(d / 2.0) * 0.5, SlideMin, SlideMax);
        P.X = x;
        S.X = x;
        S.Y = Baseline[s];
        S.Vx = S.Vy = 0;
        S.In = true;
        S.Fixed = true;
        S.Trail.Clear();
        P.St = StrikerState.Home;
        P.Cool = 12;
        P.Charge = -1;
        fx.Add(new Fx(FxKind.Spawn, S.X, S.Y, 10, Palette.Striker[s]));
    }

    private void Flick(int s, double pow)
    {
        var S = discs[s];
        var P = players[s];
        var v = MinSpeed + pow * (MaxSpeed - MinSpeed);
        S.Fixed = false;
        S.Vx = Math.Cos(P.Ang) * v;
        S.Vy = Math.Sin(P.Ang) * v;
        P.St = StrikerState.Out;
        P.T = 0;
        P.Charge = -1;
        P.Flick = ++flickN;
        Sfx.Play(FingerboardSounds.Flick, 0.6f + 0.4f * (float)pow, computer[s] ? 0.9f : 1);
        S.Flick = P.Flick;
        Stats.Flicks[s]++;
        if (Tricks)
        {
            left--;
            hint = null;
        }
        if (Turns)
        {
            flicked = true;
            turnPots.Clear();
            foul = false;
        }
        boardFlicks++;
        ai[s] = null;
    }

    private void Potted(Disc b, int p)
    {
        var (qx, qy) = Pockets[p];
        var c = Palette.Of(b);
        fx.Add(new Fx(FxKind.Ring, qx, qy, 18, c));
        fx.Add(new Fx(FxKind.Ripple, 0, 0, 26, c) { From = p });
        if (Turns) turnPots.Add((b.Kind, b.By));
        if (b.Kind != Kind.Striker) Sfx.Play(FingerboardSounds.Pocket);
        if (b.Kind == Kind.Striker)
        {
            foul = true;
            Sfx.Play(FingerboardSounds.Pocket);
            Sfx.Play(Sfx.Error, 0.6f);
            fx.Add(new Fx(FxKind.Ring, qx, qy, 24, Palette.Bad));
            return;
        }
        if (Tricks) return;
        if (!Live)
        {
            if (!Turns) respawn.Add((b.Id, Respawn));
            return;
        }
        var owner = b.Kind == Kind.Cyan ? 0 : b.Kind == Kind.Orange ? 1 : b.By;
        var v = b.Kind == Kind.Queen ? 3 : 1;
        if (owner >= 0 && b.Kind != Kind.Queen && b.By == owner)
        {
            var P = players[owner];
            if (P.ComboFlick != b.Flick)
            {
                P.ComboFlick = b.Flick;
                P.Combo = 0;
            }
            P.Combo++;
            v = P.Combo;
            if (v > 1) Stats.Combos++;
        }
        if (p == hot) v *= 2;
        if (!Turns) respawn.Add((b.Id, b.Kind == Kind.Queen ? QueenRespawn : Respawn));
        if (owner < 0) return;
        score[owner] += v;
        Stats.Pots[owner]++;
        Sfx.Play(b.Kind == Kind.Queen ? Sfx.PowerUp : v > 1 ? Sfx.Combo : Sfx.Coin, 0.7f);
        if (b.Kind == Kind.Queen)
        {
            Stats.Queens[owner]++;
            fx.Add(new Fx(FxKind.Flash, 0, 0, 22, Palette.Queen));
        }
        var text = "+" + v;
        texts.Add(new FloatText(text, qx + (qx < Mid ? 3 : -4 - (v > 9 ? 4 : 0)) - 1, qy + (qy < Mid ? 3 : -8), 50,
            v > 1 ? Palette.Hot : Palette.Striker[owner], owner == 1));
        if (ot) EndRound();
    }

    // ---------- Trick Shots ----------

    private void TricksCheck(Pad press)
    {
        if (!Live) return;
        if (press.Red && hint == null) hint = new HintState { Want = true };
        var P = players[0];
        if (press.Blue && P.St == StrikerState.Home && P.Charge < 0)
        {
            Stats.Skips++;
            NextPuzzle();
            return;
        }
        var settled = P.St == StrikerState.Home && !AnyMoving(discs) && discs.All(b => b.Fall == 0);
        if (!settled) return;
        if (discs.Any(b => !b.In && b.Kind == Kind.Orange))
        {
            Fail("BLUE IN");
            return;
        }
        if (lastLock != Stats.StrikerPots[0])
        {
            lastLock = Stats.StrikerPots[0];
            Fail("SCRATCH");
            return;
        }
        if (!discs.Any(b => b.In && b.Kind is Kind.Cyan or Kind.Queen))
        {
            Solved++;
            Phase = Phase.Round;
            t = 0;
            fx.Add(new Fx(FxKind.Flash, 0, 0, 22, Palette.Go));
            Say("CLEAR", Palette.Go, 0, 600);
            Sfx.Play(Sfx.Clear);
            return;
        }
        if (left <= 0) Fail("MISS");
    }

    private void Fail(string text)
    {
        Phase = Phase.Fail;
        t = 0;
        Stats.Fails++;
        Sfx.Play(Sfx.Miss);
        Say(text, Palette.Bad, 0, 110);
    }
}

/// <summary>Counts for the sim tests.</summary>
public sealed class Stats
{
    public readonly int[] Flicks = new int[2], Pots = new int[2], StrikerPots = new int[2], Queens = new int[2];
    public int Combos, Fails, Fouls, Overtimes, Draws, Timeouts, Clears, Skips;
    public readonly List<(int P1, int P2, bool Draw)> Rounds = new();
}
