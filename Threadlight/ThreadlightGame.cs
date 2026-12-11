using System.Diagnostics;
using Core;
using Core.Sounds;
using Core.Inputs;
using Core.Scores;
using Threadlight.Bits;

namespace Threadlight;

public enum ThreadlightMode
{
    /// <summary>One lamp-bearer, three lives, twelve mazes in four rings, a high-score table.</summary>
    Solo,
    /// <summary>Two windows side by side, the same maze each; first through the gate wins the round, best of three.</summary>
    Race,
    /// <summary>One maze on the whole screen: one player carries the lamp, the other steers the Warden. Swap each round.</summary>
    Hunt,
}

/// <summary>
/// Threadlight: carry a lamp through dark halls, light every ember at the dead ends to open the gate, and get out
/// before the oil runs dry. A red thread pays out behind you and always shows the way back; walk back over it and
/// it winds up. From the third ring the Warden roams the maze, and if it finds your thread it follows it to you.
///
/// Stick walks (hold a turn early; bends are taken for you). Green fires a flare that runs light through every hall.
/// Blue snips the thread where you stand, so the Warden loses your scent. Red dashes. Yellow pauses, as everywhere.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so the speed doesn't depend on how long a frame takes.
/// </summary>
public partial class ThreadlightGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60, Lives = 3, Flares = 2, Snips = 3;
    /// <summary>Pixels a tick. Walking is 30 LEDs (7.5 cells) a second; the Warden on your thread is 80% of that.</summary>
    public const float WalkSpeed = 0.5f, DashSpeed = 1f, WanderSpeed = 0.25f, ChaseSpeed = 0.34f, ScentSpeed = 0.4f;
    public const float HunterSpeed = 0.45f, HunterScentSpeed = 0.5f, DriftChance = 0.4f;
    public const int DashTicks = 36, DashCooldown = 300, PounceTicks = 24, PounceCooldown = 360;
    public const int EmberOilTicks = 8 * TicksPerSecond, WakeTicks = 240, ShiftWarnTicks = 80, GlareTicks = 60;
    public const int IntroTicks = 100, RespawnTicks = 60, HitTicks = 150, HitStopTicks = 8, OverTicks = 240, RoundTicks = 200;
    public const int HuntGraceTicks = 90, MaxHuntRounds = 6;
    private const double TickMs = 1000.0 / TicksPerSecond;

    private readonly ThreadlightMode mode;
    private readonly Func<double> clockMs;
    private readonly Pad[] pads = { new(), new() };
    private readonly Board[] boards;
    private readonly Dictionary<string, int> events = new();
    private readonly int runSeed;
    private readonly int[] huntScore = new int[2];
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, overTicks, roundWinner = -1, runner, lastRun;
    private bool ended, roundDone;

    public ThreadlightGame(ThreadlightMode mode = ThreadlightMode.Solo, Func<double>? clockMs = null, int? seed = null, int startMaze = 0)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        runSeed = seed ?? Environment.TickCount & 0xffff;
        boards = mode == ThreadlightMode.Race ? new[] { new Board(0, pads[0]), new Board(1, pads[1]) } : new[] { new Board(0, pads[0]) };
        if (mode == ThreadlightMode.Solo) StartMaze(boards[0], startMaze);
        else StartRound();
    }

    private bool Race => mode == ThreadlightMode.Race;
    private bool Hunt => mode == ThreadlightMode.Hunt;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "threadlight-1p";
    public string HighScoreTitle => "THREADLIGHT";
    public int FinalScore => mode == ThreadlightMode.Solo ? boards[0].Score : 0;

    // Read-only views, for tests and tools.
    public int Ticks => tick;
    public bool Ended => ended;
    public int Round { get; private set; }
    /// <summary>In Hunt, which player carries the lamp this round.</summary>
    public int Runner => runner;
    public Labyrinth LabOf(int board) => boards[board].Lab;
    public (int X, int Y) PlayerOf(int board) => (boards[board].Me.X, boards[board].Me.Y);
    public (int X, int Y, bool Awake, bool Scent)? WardenOf(int board) =>
        boards[board].W is { } w ? (w.M.X, w.M.Y, w.Wake <= 0, w.Scent) : null;
    public IReadOnlyList<int> ThreadOf(int board) => boards[board].Thread;
    public int ScoreOf(int seat) => Hunt ? huntScore[seat] : boards[seat].Score;
    public int LivesOf(int board) => boards[board].Lives;
    public int WinsOf(int board) => boards[board].Wins;
    public int MazeNumber(int board) => boards[board].MazeNo;
    public string PhaseOf(int board) => boards[board].Phase.ToString();
    public int EmbersOf(int board) => boards[board].Got;
    public float OilSecondsOf(int board) => boards[board].Oil / TicksPerSecond;
    public int FlaresOf(int board) => boards[board].FlaresLeft;
    public int SnipsOf(int board) => boards[board].SnipsLeft;
    public bool GateOpen(int board) => boards[board].Got >= boards[board].Lab.EmberCount;
    /// <summary>How often something happened: EMBER, OPEN, ESCAPE, CAUGHT, LAMP OUT, FLARE, SNIP, DASH, POUNCE, SHIFT, SCENT.</summary>
    public int Count(string what) => events.GetValueOrDefault(what);
    private void Note(string what)
    {
        events[what] = Count(what) + 1;
        switch (what)
        {
            case "DASH": Sfx.Play(Sfx.Dash, 0.8f); break;
            case "EMBER": Sfx.PlayVaried(Sfx.Pickup); break;
            case "OPEN": Sfx.Play(Sfx.PowerUp); break;
            case "ESCAPE": Sfx.Play(Sfx.LevelUp); break;
            case "FLARE": Sfx.Play(ThreadlightSounds.Flare); break;
            case "SNIP": Sfx.Play(ThreadlightSounds.Snip); break;
            case "SCENT": Sfx.Play(ThreadlightSounds.Scent); break;
            case "POUNCE": Sfx.Play(Sfx.Whoosh); break;
            case "SHIFT": Sfx.Play(Sfx.Scrape, 1.5f, 0.7f); break;
            case "CAUGHT": Sfx.Play(Sfx.Hurt); break;
            case "LAMP OUT": Sfx.Play(Sfx.PowerDown); break;
        }
    }

    private enum Phase { Intro, Play, Hit, Clear, RoundEnd, Over }

    /// <summary>One controller's state, read each frame and used at the next tick.</summary>
    private sealed class Pad
    {
        public readonly bool[] Held = new bool[4];
        public int LastDir = -1;
        public bool GreenWas, BlueWas, RedWas, Flare, Snip, Dash;
        public (bool Red, bool Green, bool Blue) LightsShown;
        public int LightsAt = -999;

        public int Want
        {
            get
            {
                if (LastDir >= 0 && Held[LastDir]) return LastDir;
                for (var k = 0; k < 4; k++)
                    if (Held[k]) return k;
                return -1;
            }
        }

        public (bool Flare, bool Snip, bool Dash) Take()
        {
            var r = (Flare, Snip, Dash);
            Flare = Snip = Dash = false;
            return r;
        }
    }

    private sealed class Warden
    {
        public readonly Mover M = new();
        public int Wake, Want = -1, DashT, DashCd;
        public bool Scent, Chase;
    }

    /// <summary>One maze being played, and the window it's drawn in.</summary>
    private sealed class Board
    {
        public Board(int id, Pad runner)
        {
            Id = id;
            Runner = runner;
        }

        public readonly int Id;
        public Pad Runner;
        public Pad? Hunter;
        public Labyrinth Lab = null!;
        public readonly Mover Me = new();
        public readonly List<int> Thread = new();
        public Warden? W;
        public Labyrinth.Swap? Swap;
        public int SwapT, ShiftT;
        public Random Rng = new(1);
        public Phase Phase;
        public int Pt, Stop, IntroLen, MazeNo, Score, Lives = ThreadlightGame.Lives, Wins, Got;
        public float Oil, OilMax;
        public int FlaresLeft, SnipsLeft, DashT, DashCd, Glare;
        public int[]? FlareDist;
        public float FlareFront;
        public int FlareMax;
        public string Why = "";
        public bool Escaped;
        // Effects.
        public readonly List<Mote> Motes = new();
        public readonly List<Spread> Rings = new();
        public int Shake, Flash, Banner, HudFlash;
        public string BannerText = "";
        public float CamX, CamY;
        // Scratch for lighting and the Warden, sized to the maze.
        public float[] Light = Array.Empty<float>();
        public int[] Glow = Array.Empty<int>(), Dist = Array.Empty<int>(), Near = Array.Empty<int>(), FlareBuf = Array.Empty<int>();
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(0, console);

    /// <summary>In the race, player 2's window is turned round to face them, so their stick reads straight. In
    /// Hunt the screen faces player 1, so player 2's stick is turned round instead.</summary>
    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode == ThreadlightMode.Solo) return;
        Read(1, Hunt ? new PlayerConsoleInversionDecorator(console) : console);
    }

    private void Read(int seat, IPlayerConsole console)
    {
        var p = pads[seat];
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        var now = new[] { stick.IsUp(), stick.IsRight(), stick.IsDown(), stick.IsLeft() };
        for (var k = 0; k < 4; k++)
        {
            if (now[k] && !p.Held[k]) p.LastDir = k;
            p.Held[k] = now[k];
        }
        bool green = buttons.IsGreenPushed(), blue = buttons.IsBluePushed(), red = buttons.IsRedPushed();
        if (green && !p.GreenWas) p.Flare = true;
        if (blue && !p.BlueWas) p.Snip = true;
        if (red && !p.RedWas) p.Dash = true;
        p.GreenWas = green;
        p.BlueWas = blue;
        p.RedWas = red;

        // Green: flares left. Blue: snips left. Red: dash ready. Written only when they change (each write is a
        // slow I2C transfer), or every half second.
        var lights = LightsFor(p);
        if (lights == p.LightsShown && tick - p.LightsAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: false);
        p.LightsShown = lights;
        p.LightsAt = tick;
    }

    private (bool Red, bool Green, bool Blue) LightsFor(Pad p)
    {
        if (ended) return default;
        foreach (var b in boards)
        {
            if (b.Phase != Phase.Play) continue;
            if (b.Runner == p) return (b.DashCd == 0, b.FlaresLeft > 0 && b.FlareDist == null, b.SnipsLeft > 0 && b.Thread.Count > 1);
            if (b.Hunter == p && b.W != null) return (b.W.DashCd == 0 && b.W.Wake <= 0, false, false);
        }
        return default;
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
        for (var i = 0; i < Math.Min(ticks, 10); i++) Tick();
    }

    private void Tick()
    {
        tick++;
        foreach (var b in boards)
        {
            UpdateEffects(b);
            BoardTick(b);
            FollowCamera(b, false);
        }
        if (mode != ThreadlightMode.Solo && !ended && roundDone && boards[0].Phase == Phase.RoundEnd && boards[0].Pt > RoundTicks) AfterRound();
        if (!ended) return;
        if (++overTicks > OverTicks && State == GameOverState.None) State = Outcome();
    }

    private GameOverState Outcome()
    {
        if (mode == ThreadlightMode.Solo) return GameOverState.EndOfGame;
        int a = Race ? boards[0].Wins : huntScore[0], b = Race ? boards[1].Wins : huntScore[1];
        return a > b ? GameOverState.Player1Wins : a < b ? GameOverState.Player2Wins : GameOverState.Draw;
    }

    private void BoardTick(Board b)
    {
        var (flare, snip, dash) = b.Runner.Take();
        var pounce = b.Hunter?.Take().Dash ?? false;
        if (b.Stop > 0)
        {
            b.Stop--;
            return;
        }
        b.Pt++;
        switch (b.Phase)
        {
            case Phase.Intro:
                if (b.Pt >= b.IntroLen)
                {
                    b.Phase = Phase.Play;
                    b.Pt = 0;
                }
                return;
            case Phase.Hit:
                if (b.Pt > HitTicks) AfterHit(b);
                return;
            case Phase.Clear:
                Tally(b);
                return;
            case Phase.Play:
                Play(b, flare, snip, dash, pounce);
                return;
        }
    }

    private void Play(Board b, bool flare, bool snip, bool dash, bool pounce)
    {
        var lab = b.Lab;
        if (flare && b.FlaresLeft > 0 && b.FlareDist == null) Flare(b);
        if (snip && b.SnipsLeft > 0 && b.Thread.Count > 1) Snip(b);
        if (dash && b.DashCd == 0)
        {
            b.DashT = DashTicks;
            b.DashCd = DashCooldown;
            Note("DASH");
        }
        if (b.DashT > 0) b.DashT--;
        if (b.DashCd > 0) b.DashCd--;

        b.Me.Acc += b.DashT > 0 ? DashSpeed : WalkSpeed;
        while (b.Me.Acc >= 1 && b.Phase == Phase.Play)
        {
            b.Me.Acc--;
            if (!b.Me.Step(lab, b.Runner.Want)) continue;
            if (b.DashT > 0 && tick % 2 == 0) b.Motes.Add(new(b.Me.X, b.Me.Y, 0, 0, 0x8a6a3a, 10, 0));
            if (b.Me.AtNode) EnterCell(b, b.Me.Cell(lab));
        }
        if (b.Phase != Phase.Play) return;

        WardenTick(b, pounce);
        if (b.Phase != Phase.Play) return;

        if (b.FlareDist != null)
        {
            b.FlareFront += 0.35f;
            for (var c = 0; c < lab.N; c++)
                if (b.FlareDist[c] >= 0 && b.FlareDist[c] <= b.FlareFront) lab.Seen[c] = true;
            if (b.FlareFront > b.FlareMax + 3) b.FlareDist = null;
        }
        ShiftTick(b);
        if (b.Glare > 0) b.Glare--;
        b.Oil--;
        if (b.Oil <= 0)
        {
            b.Oil = 0;
            Hit(b, "LAMP OUT");
        }
    }

    private void EnterCell(Board b, int c)
    {
        var lab = b.Lab;
        var th = b.Thread;
        // Back over the thread (or round a loop to it) and it winds up to here; otherwise it pays out.
        var i = th.LastIndexOf(c);
        if (i >= 0) th.RemoveRange(i + 1, th.Count - i - 1);
        else th.Add(c);

        if (lab.Ember[c])
        {
            lab.Ember[c] = false;
            b.Got++;
            if (!Hunt) b.Score += 100;
            b.Oil = Math.Min(b.OilMax, b.Oil + EmberOilTicks);
            b.HudFlash = 12;
            Sparks(b, b.Me.X, b.Me.Y, Ember, 16, 0.9f);
            Note("EMBER");
            if (b.Got == lab.EmberCount)
            {
                b.Banner = 70;
                b.BannerText = "GATE OPEN";
                var (gx, gy) = Centre(lab, lab.Gate);
                b.Rings.Add(new(gx, gy, 14, GateCol));
                Sparks(b, gx, gy, GateCol, 20, 1.2f);
                Note("OPEN");
            }
        }
        if (c == lab.Gate && b.Got >= lab.EmberCount) Escape(b);
    }

    private void Escape(Board b)
    {
        Note("ESCAPE");
        b.Rings.Add(new(b.Me.X, b.Me.Y, 18, Lamp));
        Sparks(b, b.Me.X, b.Me.Y, GateCol, 24, 1.3f);
        b.Escaped = true;
        switch (mode)
        {
            case ThreadlightMode.Solo:
                b.Phase = Phase.Clear;
                b.Pt = 0;
                break;
            case ThreadlightMode.Race:
                if (!roundDone) EndRound(b.Id);
                break;
            default:
                EndHuntRound(b);
                break;
        }
    }

    /// <summary>After a solo escape: the oil left counts into the score, a second at a time, then the unused flares.</summary>
    private void Tally(Board b)
    {
        if (b.Oil > 0)
        {
            var k = Math.Min(b.Oil, TicksPerSecond);
            b.Oil -= k;
            b.Score += 10;
            b.Pt = 0;
            return;
        }
        if (b.FlaresLeft > 0 && b.Pt > 12)
        {
            b.FlaresLeft--;
            b.Score += 50;
            b.HudFlash = 8;
            b.Pt = 0;
            return;
        }
        if (b.Pt > 90) StartMaze(b, b.MazeNo + 1);
    }

    private void Flare(Board b)
    {
        var lab = b.Lab;
        b.FlareDist = lab.Distances(b.Me.Cell(lab), int.MaxValue, b.FlareBuf);
        b.FlareMax = b.FlareDist.Max();
        b.FlareFront = 0;
        b.FlaresLeft--;
        Sparks(b, b.Me.X, b.Me.Y, FlareCol, 12, 1.1f);
        Note("FLARE");
        if (Race)
        {
            // Your flare also lights your rival's maze for a moment.
            var rival = boards[1 - b.Id];
            rival.Glare = GlareTicks;
        }
    }

    private void Snip(Board b)
    {
        var lab = b.Lab;
        for (var i = 0; i < b.Thread.Count - 1; i++)
        {
            var (x, y) = Centre(lab, b.Thread[i]);
            b.Motes.Add(new(x + Rand(-1, 1), y + Rand(-1, 1), Rand(-0.3f, 0.3f), Rand(-0.35f, 0.1f), ThreadCol, 20 + (int)Rand(0, 25), 0));
        }
        var last = b.Thread[^1];
        b.Thread.Clear();
        b.Thread.Add(last);
        b.SnipsLeft--;
        if (b.W != null) b.W.Scent = false;
        Note("SNIP");
    }

    // ---------- The Warden ----------

    private Warden NewWarden(Board b, int wake)
    {
        var w = new Warden { Wake = wake };
        w.M.Place(b.Lab, b.Lab.Gate);
        return w;
    }

    private void WardenTick(Board b, bool pounce)
    {
        var w = b.W;
        if (w == null) return;
        if (w.Wake > 0)
        {
            w.Wake--;
            return;
        }
        var lab = b.Lab;
        var wasScent = w.Scent;
        w.Scent = b.Thread.Contains(w.M.Cell(lab));
        if (w.Scent && !wasScent) Note("SCENT");
        float speed;
        if (b.Hunter != null)
        {
            if (pounce && w.DashCd == 0)
            {
                w.DashT = PounceTicks;
                w.DashCd = PounceCooldown;
                Note("POUNCE");
            }
            if (w.DashT > 0) w.DashT--;
            if (w.DashCd > 0) w.DashCd--;
            speed = w.DashT > 0 ? DashSpeed : w.Scent ? HunterScentSpeed : HunterSpeed;
        }
        else speed = w.Scent ? ScentSpeed : w.Chase ? ChaseSpeed : WanderSpeed;

        w.M.Acc += speed;
        while (w.M.Acc >= 1)
        {
            w.M.Acc--;
            if (b.Hunter == null && w.M.AtNode) w.Want = Choose(b, w);
            w.M.Step(lab, b.Hunter?.Want ?? w.Want);
        }
        if (Math.Abs(w.M.X - b.Me.X) + Math.Abs(w.M.Y - b.Me.Y) <= 3) Hit(b, "CAUGHT");
    }

    /// <summary>At a cell centre: follow the thread towards its end if standing on it; hunt the lamp if it's within
    /// six steps; otherwise wander, never doubling back unless it's a dead end.</summary>
    private int Choose(Board b, Warden w)
    {
        var lab = b.Lab;
        var c = w.M.Cell(lab);
        var th = b.Thread;
        var i = th.IndexOf(c);
        w.Scent = i >= 0;
        if (i >= 0 && i < th.Count - 1)
        {
            for (var k = 0; k < 4; k++)
                if (lab.Opens(c, k) && lab.Next(c, k) == th[i + 1]) return k;
        }
        var d = lab.Distances(b.Me.Cell(lab), 6, b.Near);
        w.Chase = d[c] > 0;
        if (d[c] > 0)
            for (var k = 0; k < 4; k++)
                if (lab.Opens(c, k) && d[lab.Next(c, k)] == d[c] - 1) return k;
        if (d[c] == 0) return -1;
        int back = w.M.Cur >= 0 ? (w.M.Cur + 2) & 3 : -1, n = 0;
        // It drifts towards the lamp: at some junctions it takes the way that leads closer.
        if (b.Rng.NextDouble() < DriftChance)
        {
            var far = lab.Distances(b.Me.Cell(lab), int.MaxValue, b.Near);
            for (var k = 0; k < 4; k++)
                if (lab.Opens(c, k) && far[lab.Next(c, k)] == far[c] - 1) return k;
        }
        Span<int> ex = stackalloc int[4];
        for (var k = 0; k < 4; k++)
            if (lab.Opens(c, k) && k != back) ex[n++] = k;
        return n > 0 ? ex[b.Rng.Next(n)] : back;
    }

    // ---------- Shifting halls ----------

    private void ShiftTick(Board b)
    {
        var every = b.Lab.Spec.ShiftEvery;
        if (every <= 0) return;
        if (b.Swap != null)
        {
            if (--b.SwapT <= 0) ApplySwap(b);
            return;
        }
        if (--b.ShiftT > 0) return;
        var lab = b.Lab;
        var pc = b.Me.Cell(lab);
        int px = lab.X(pc), py = lab.Y(pc);
        var wc = b.W != null ? b.W.M.Cell(lab) : -1;
        b.Swap = lab.PlanSwap(b.Rng,
            c => Math.Abs(lab.X(c) - px) + Math.Abs(lab.Y(c) - py) <= 2 || c == wc,
            (x, y) => OnThread(b, x, y));
        b.SwapT = ShiftWarnTicks;
        if (b.Swap == null) b.ShiftT = TicksPerSecond;
    }

    private static bool OnThread(Board b, int x, int y)
    {
        var th = b.Thread;
        for (var i = 1; i < th.Count; i++)
            if ((th[i] == x && th[i - 1] == y) || (th[i] == y && th[i - 1] == x)) return true;
        return false;
    }

    private void ApplySwap(Board b)
    {
        var s = b.Swap!;
        var lab = b.Lab;
        if (OnThread(b, s.C, lab.Next(s.C, s.D)))
        {
            // You walked through it while it flickered: it stays open, and another one goes later.
            b.Swap = null;
            b.ShiftT = TicksPerSecond;
            return;
        }
        bool Close(int x, int y) => lab.SidePixels(s.C, s.D).Any(p => Math.Abs(p.X - x) <= 1 && Math.Abs(p.Y - y) <= 1);
        if (Close(b.Me.X, b.Me.Y) || (b.W != null && Close(b.W.M.X, b.W.M.Y)))
        {
            b.SwapT = 10;
            return;
        }
        lab.Apply(s);
        b.Swap = null;
        b.ShiftT = lab.Spec.ShiftEvery;
        Note("SHIFT");
    }

    // ---------- Mazes, hits and rounds ----------

    private void StartMaze(Board b, int no)
    {
        b.MazeNo = no;
        var all = MazeSpecs.Solo;
        int index, lap;
        if (no < all.Length)
        {
            index = no;
            lap = 0;
        }
        else
        {
            var loop = all.Length - MazeSpecs.LoopFrom;
            index = MazeSpecs.LoopFrom + (no - all.Length) % loop;
            lap = 1 + (no - all.Length) / loop;
        }
        var spec = all[index];
        Setup(b, spec, spec.Seed + lap * 1000, MathF.Pow(0.8f, lap));
    }

    private void Setup(Board b, MazeSpec spec, int seed, float oilScale)
    {
        var lab = Labyrinth.Build(spec, seed);
        b.Lab = lab;
        b.Light = new float[lab.N];
        b.Glow = new int[lab.N];
        b.Dist = new int[lab.N];
        b.Near = new int[lab.N];
        b.FlareBuf = new int[lab.N];
        b.Rng = new Random(seed ^ 0x5bd1);
        b.OilMax = b.Oil = spec.Oil * TicksPerSecond * oilScale;
        b.Got = 0;
        b.FlaresLeft = Flares;
        b.SnipsLeft = Snips;
        b.DashT = b.DashCd = b.Glare = 0;
        b.FlareDist = null;
        b.Swap = null;
        b.ShiftT = spec.ShiftEvery;
        b.Escaped = false;
        b.W = Hunt ? NewWarden(b, HuntGraceTicks) : spec.Warden ? NewWarden(b, WakeTicks) : null;
        Respawn(b);
        Enter(b, IntroTicks);
    }

    private static void Respawn(Board b)
    {
        b.Me.Place(b.Lab, b.Lab.Start);
        b.Thread.Clear();
        b.Thread.Add(b.Lab.Start);
    }

    private void Enter(Board b, int introLen)
    {
        b.Phase = Phase.Intro;
        b.IntroLen = introLen;
        b.Pt = 0;
        b.Stop = 0;
        b.Banner = 0;
        b.Motes.Clear();
        b.Rings.Clear();
        b.Runner.Take();
        FollowCamera(b, true);
    }

    private void Hit(Board b, string why)
    {
        b.Phase = Phase.Hit;
        b.Pt = 0;
        b.Stop = HitStopTicks;
        b.Why = why;
        b.Flash = 10;
        b.Shake = 12;
        Sparks(b, b.Me.X, b.Me.Y, why == "CAUGHT" ? Eye : Lamp, 26, 1.2f);
        Note(why);
    }

    private void AfterHit(Board b)
    {
        if (Hunt)
        {
            EndHuntRound(b);
            return;
        }
        if (!Race)
        {
            b.Lives--;
            if (b.Lives <= 0)
            {
                b.Phase = Phase.Over;
                b.Pt = 0;
                ended = true;
                overTicks = 0;
                return;
            }
        }
        // Back to the entrance with the embers you've lit, the lamp at least half full, and the Warden home.
        Respawn(b);
        if (b.W != null) b.W = NewWarden(b, WakeTicks * 5 / 8);
        b.Oil = Math.Max(b.Oil, b.OilMax / 2);
        b.FlareDist = null;
        b.Swap = null;
        b.ShiftT = b.Lab.Spec.ShiftEvery;
        b.DashT = 0;
        Enter(b, RespawnTicks);
    }

    private void StartRound()
    {
        Round++;
        roundDone = false;
        roundWinner = -1;
        if (Race)
        {
            var spec = MazeSpecs.Race[(Round - 1) % MazeSpecs.Race.Length];
            var seed = spec.Seed + runSeed * 7 + Round * 1000;
            foreach (var b in boards) Setup(b, spec, seed, 1);
            return;
        }
        runner = (Round - 1) % 2;
        var board = boards[0];
        board.Runner = pads[runner];
        board.Hunter = pads[1 - runner];
        var hunt = MazeSpecs.Hunt;
        Setup(board, hunt, hunt.Seed + runSeed * 7 + Round * 1000, 1);
    }

    private void EndRound(int winner)
    {
        roundDone = true;
        roundWinner = winner;
        boards[winner].Wins++;
        foreach (var b in boards)
        {
            b.Phase = Phase.RoundEnd;
            b.Pt = 0;
        }
    }

    /// <summary>A run scores 100 an ember, and 300 plus 5 a second of oil left for getting out.</summary>
    private void EndHuntRound(Board b)
    {
        if (roundDone) return;
        roundDone = true;
        lastRun = b.Got * 100 + (b.Escaped ? 300 + (int)(b.Oil / TicksPerSecond) * 5 : 0);
        huntScore[runner] += lastRun;
        if (!b.Escaped && b.W != null) Note("HUNTER WINS");
        b.Phase = Phase.RoundEnd;
        b.Pt = 0;
    }

    private void AfterRound()
    {
        var over = Race
            ? boards.Any(b => b.Wins >= 2)
            : (Round % 2 == 0 && huntScore[0] != huntScore[1]) || Round >= MaxHuntRounds;
        if (!over)
        {
            StartRound();
            return;
        }
        foreach (var b in boards)
        {
            b.Phase = Phase.Over;
            b.Pt = 0;
        }
        ended = true;
        overTicks = 0;
    }
}
