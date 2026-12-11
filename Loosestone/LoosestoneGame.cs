using System.Diagnostics;
using Core;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;
using Loosestone.Bits;

namespace Loosestone;

public enum LoosestoneMode
{
    /// <summary>One miner, three lives, the four caves in turn, a high-score table.</summary>
    Solo,
    /// <summary>Two miners in the same cave side by side, first out of the lift wins the round, best of three.</summary>
    Race,
}

/// <summary>
/// Loosestone: Cobb digs through a cave after gems while everything he undermines comes down. Stones
/// and gems fall and roll; a falling stone crushes him. Collect the quota and the lift opens. The stick
/// walks and digs (lean on a stone to push it), Green held reaches into the next cell without stepping,
/// Red shores up the cell in front with a prop, Blue lights a charge. Holding Green with the stick
/// centred for three seconds gives up a cave you've trapped yourself in. Yellow pauses, as everywhere.
///
/// Runs in fixed 60-per-second ticks timed by a clock; the world moves every eighth tick.
/// </summary>
public partial class LoosestoneGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60, StepEvery = 8, Lives = 3;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int IntroTicks = 90, RaceIntroTicks = 60, DeathTicks = 150, OverTicks = 240, RoundTicks = 200;
    public const int GiveUpTicks = 180, GiveUpWarn = 45, HitStopTicks = 7;

    private readonly LoosestoneMode mode;
    private readonly Func<double> clockMs;
    private readonly Seat[] seats;
    private readonly Dictionary<string, int> events = new();
    private readonly int raceSeed;
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, overTicks, roundWinner = -1;
    private bool ended;

    public LoosestoneGame(LoosestoneMode mode = LoosestoneMode.Solo, Func<double>? clockMs = null, int? seed = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        raceSeed = seed ?? Environment.TickCount & 0xffff;
        seats = Race ? new[] { new Seat(0), new Seat(1) } : new[] { new Seat(0) };
        if (Race) StartRound();
        else StartCave(seats[0], 0);
    }

    private bool Race => mode == LoosestoneMode.Race;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "loosestone-1p";
    public string HighScoreTitle => "LOOSESTONE";
    public int FinalScore => Race ? 0 : seats[0].Score;

    // Read-only views, for tests and tools.
    public int Ticks => tick;
    public bool Ended => ended;
    public int Round { get; private set; }
    public Cave CaveOf(int seat) => seats[seat].Cave;
    public int ScoreOf(int seat) => seats[seat].Score;
    public int LivesOf(int seat) => seats[seat].Lives;
    public int WinsOf(int seat) => seats[seat].Wins;
    public int CaveNumber(int seat) => seats[seat].CaveNo;
    public string PhaseOf(int seat) => seats[seat].Phase.ToString();
    /// <summary>How often something happened: CRUSHED, BITTEN, BLOWN UP, OUT OF TIME, GAVE UP (deaths), DIG, GEM,
    /// OPEN, EXIT, BOOM, BUGGEM, PROP, CHARGE, TAKE, PUSH, ROCKFALL, LAND.</summary>
    public int Count(string what) => events.GetValueOrDefault(what);
    private void Note(string what) => events[what] = Count(what) + 1;

    private enum Phase { Intro, Play, Dead, Win, RoundEnd, Over }

    private sealed class Seat
    {
        public Seat(int id) => Id = id;
        public readonly int Id;
        public Cave Cave = null!;
        public Phase Phase;
        public int Pt, Lives = LoosestoneGame.Lives, Score, CaveNo, Wins, Sub, Stop;
        // Input, read each frame, used at the next world step.
        public bool[] Held = new bool[4];
        public bool Green, RedWas, BlueWas, PropPress, ChargePress;
        public int LastDir = -1, Tap = -1, GreenStill;
        public (bool Red, bool Green, bool Blue) LightsShown;
        public int LightsAt = -999;
        // Effects.
        public readonly List<Mote> Motes = new();
        public readonly List<Spread> Rings = new();
        public int Shake, Flash, Banner, HudFlash;
        public string BannerText = "";
        public float CamX, CamY;
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(seats[0], console);

    /// <summary>Player 2's window is turned round to face them, so their stick reads straight.</summary>
    public void Handle2PInput(IPlayerConsole console)
    {
        if (Race) Read(seats[1], console);
    }

    private void Read(Seat s, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        var now = new[] { stick.IsUp(), stick.IsRight(), stick.IsDown(), stick.IsLeft() };
        for (var k = 0; k < 4; k++)
        {
            if (now[k] && !s.Held[k])
            {
                s.LastDir = k;
                s.Tap = k;
            }
            s.Held[k] = now[k];
        }
        s.Green = buttons.IsGreenPushed();
        var red = buttons.IsRedPushed();
        var blue = buttons.IsBluePushed();
        if (red && !s.RedWas) s.PropPress = true;
        if (blue && !s.BlueWas) s.ChargePress = true;
        s.RedWas = red;
        s.BlueWas = blue;

        // Green: lit while held. Red: props left. Blue: charges left. Written only when they change (each
        // write is a slow I2C transfer), or every half second.
        var on = !ended && s.Phase == Phase.Play && !s.Cave.Dead;
        var lights = (Red: on && s.Cave.Props > 0, Green: on && s.Green, Blue: on && s.Cave.Charges > 0);
        if (lights == s.LightsShown && tick - s.LightsAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: false);
        s.LightsShown = lights;
        s.LightsAt = tick;
    }

    private static int WantDir(Seat s)
    {
        if (s.LastDir >= 0 && s.Held[s.LastDir]) return s.LastDir;
        for (var k = 0; k < 4; k++)
            if (s.Held[k]) return k;
        return s.Tap;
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
        foreach (var s in seats)
        {
            UpdateEffects(s);
            SeatTick(s);
            FollowCamera(s);
        }
        if (Race && !ended && roundWinner >= 0 && seats[0].Pt > RoundTicks) AfterRound();
        if (!ended) return;
        if (++overTicks > OverTicks && State == GameOverState.None)
            State = !Race ? GameOverState.EndOfGame : seats[0].Wins > seats[1].Wins ? GameOverState.Player1Wins : GameOverState.Player2Wins;
    }

    private void SeatTick(Seat s)
    {
        if (s.Stop > 0)
        {
            s.Stop--;
            return;
        }
        s.Pt++;
        var cave = s.Cave;
        switch (s.Phase)
        {
            case Phase.Intro:
                if (s.Pt == (Race ? RaceIntroTicks : IntroTicks) - 28) Arrival(s);
                if (s.Pt < (Race ? RaceIntroTicks : IntroTicks)) return;
                s.Phase = Phase.Play;
                s.Pt = 0;
                cave.Arrive();
                s.Sub = StepEvery - 1;
                break;
            case Phase.Play:
                var secondsBefore = (int)Math.Ceiling(cave.TimeLeft);
                cave.TimeLeft -= 1.0 / TicksPerSecond;
                var secondsNow = (int)Math.Ceiling(cave.TimeLeft);
                if (secondsNow < secondsBefore && secondsNow is > 0 and <= 10) Sfx.Play(secondsNow % 2 == 0 ? Sfx.TickTock : Sfx.Tock);
                if (cave.TimeLeft <= 0)
                {
                    cave.TimeLeft = 0;
                    cave.Detonate(Race ? "TIME UP" : "OUT OF TIME");
                    Drain(s);
                    return;
                }
                var still = s.Green && !s.Held.Any(h => h);
                s.GreenStill = still ? s.GreenStill + 1 : 0;
                if (s.GreenStill >= GiveUpTicks)
                {
                    cave.Detonate("GAVE UP");
                    Drain(s);
                    return;
                }
                break;
            case Phase.Dead:
                if (s.Pt > DeathTicks)
                {
                    AfterDeath(s);
                    return;
                }
                break;
            case Phase.Win:
                if (cave.TimeLeft > 0)
                {
                    var k = Math.Min(2, cave.TimeLeft);
                    cave.TimeLeft -= k;
                    s.Score += (int)Math.Round(k * 5);
                    s.Pt = 0;
                }
                else if (s.Pt > 80) StartCave(s, s.CaveNo + 1);
                return;
            default:
                return;
        }
        if (++s.Sub < StepEvery) return;
        s.Sub = 0;
        cave.WantDir = WantDir(s);
        cave.Reach = s.Green;
        cave.PropPress = s.PropPress;
        cave.ChargePress = s.ChargePress;
        s.PropPress = s.ChargePress = false;
        s.Tap = -1;
        cave.Step();
        Drain(s);
    }

    private void Drain(Seat s)
    {
        var cave = s.Cave;
        foreach (var e in cave.Events.ToArray()) Happened(s, e);
        cave.Events.Clear();
    }

    private void Happened(Seat s, Happening e)
    {
        var cave = s.Cave;
        float x = e.X * 4 + 2, y = e.Y * 4 + 2;
        switch (e.What)
        {
            case "DIG":
                Sfx.PlayVaried(Sfx.Scrape, 0.6f);
                Crumbs(s, e.X, e.Y);
                break;
            case "LAND":
                if (e.Kind == Cell.Stone) Sfx.PlayVaried(Sfx.Land, 0.8f);
                else Sfx.PlayVaried(Sfx.Tick, 0.5f, 0.7f);
                if (e.Kind == Cell.Stone)
                    for (var k = 0; k < 3; k++) s.Motes.Add(new(x - 1 + Rand(0, 2), y + 2, Rand(-0.7f, 0.7f), Rand(-0.5f, 0), Dust, 8 + (int)Rand(0, 6), 0.05f));
                else s.Motes.Add(new(x, y - 2, 0, -0.2f, 0xffffff, 8, 0));
                break;
            case "GEM":
                Sfx.Play(Sfx.Coin, 0.7f, 0.9f + Math.Min(0.5f, cave.Gems * 0.03f));
                s.Score += cave.Gems > cave.Spec.Quota ? 25 : 10;
                s.HudFlash = 10;
                for (var k = 0; k < 8; k++) s.Motes.Add(new(x, y, Rand(-0.9f, 0.9f), Rand(-1.3f, 0.5f), k % 2 == 0 ? GemMid : 0xffffff, 14 + (int)Rand(0, 8), 0.03f));
                break;
            case "OPEN":
                Sfx.Play(Sfx.PowerUp);
                s.Banner = 70;
                s.BannerText = Race ? "OPEN" : "EXIT OPEN";
                s.Rings.Add(new(x, y, 22, GemMid));
                break;
            case "BOOM" or "BUGGEM":
                Sfx.Play(e.What == "BUGGEM" ? Sfx.BigExplosion : Sfx.Explosion, 0.8f);
                Blast(s, x, y, e.What == "BUGGEM");
                if (e.What == "BUGGEM" && Race)
                {
                    var rival = seats[1 - s.Id];
                    if (rival.Phase == Phase.Play) rival.Cave.Rockfall();
                }
                break;
            case "ROCKFALL":
                Sfx.Play(Sfx.Warning, 0.8f);
                s.Banner = 50;
                s.BannerText = "ROCKFALL";
                s.Shake = Math.Max(s.Shake, 6);
                break;
            case "DEATH":
                s.Phase = Phase.Dead;
                s.Pt = 0;
                s.Stop = HitStopTicks;
                Sfx.Play(Sfx.Die);
                Note(cave.Why);
                break;
            case "EXIT":
                Sfx.Play(Race ? Sfx.Score : Sfx.LevelUp);
                s.Rings.Add(new(x, y, 16, Lamp));
                for (var k = 0; k < 14; k++) s.Motes.Add(new(x, y + 1, Rand(-0.4f, 0.4f), Rand(-1.6f, 0), k % 2 == 0 ? Lamp : GemMid, 24, 0));
                if (Race)
                {
                    if (roundWinner < 0) EndRound(s.Id);
                }
                else
                {
                    s.Phase = Phase.Win;
                    s.Pt = 0;
                }
                break;
            case "PROP" or "CHARGE" or "TAKE":
                Sfx.Play(e.What == "CHARGE" ? Sfx.Place : e.What == "PROP" ? Sfx.Click : Sfx.Pickup);
                Crumbs(s, e.X, e.Y);
                break;
        }
        Note(e.What);
    }

    // ---------- Caves, deaths and rounds ----------

    private void StartCave(Seat s, int caveNo)
    {
        s.CaveNo = caveNo;
        var spec = CaveSpec.Solo[caveNo % CaveSpec.Solo.Length];
        var lap = caveNo / CaveSpec.Solo.Length;
        s.Cave = Cave.Build(spec, spec.Seed + lap * 1000);
        s.Cave.TimeLeft = Math.Round(spec.Time * Math.Pow(0.85, lap));
        Enter(s);
    }

    private void Enter(Seat s)
    {
        s.Phase = Phase.Intro;
        s.Pt = 0;
        s.Sub = 0;
        s.Banner = 0;
        s.Stop = 0;
        s.GreenStill = 0;
        s.PropPress = s.ChargePress = false;
        s.Motes.Clear();
        s.Rings.Clear();
        var (vw, _) = View(s);
        s.CamX = Math.Clamp(s.Cave.StartX * 4 + 2 - vw / 2f, 0, Math.Max(0, s.Cave.W * 4 - vw));
        s.CamY = Math.Clamp(s.Cave.StartY * 4 + 2 - 28f, 0, Math.Max(0, s.Cave.H * 4 - ViewH));
    }

    private CaveSpec RoundSpec => CaveSpec.Race[(Round - 1) % CaveSpec.Race.Length];
    private int RoundSeed => RoundSpec.Seed + raceSeed * 7 + Round * 1000;

    private void StartRound()
    {
        Round++;
        roundWinner = -1;
        foreach (var s in seats)
        {
            s.Cave = Cave.Build(RoundSpec, RoundSeed);
            Enter(s);
        }
    }

    private void EndRound(int winner)
    {
        roundWinner = winner;
        seats[winner].Wins++;
        foreach (var s in seats)
        {
            s.Phase = Phase.RoundEnd;
            s.Pt = 0;
        }
    }

    private void AfterRound()
    {
        if (seats.Any(s => s.Wins >= 2))
        {
            foreach (var s in seats) s.Phase = Phase.Over;
            ended = true;
            overTicks = 0;
            return;
        }
        StartRound();
    }

    private void AfterDeath(Seat s)
    {
        if (Race)
        {
            // A fresh copy of the round's cave: the dig starts again, while the rival carries on.
            s.Cave = Cave.Build(RoundSpec, RoundSeed);
            Enter(s);
            return;
        }
        s.Lives--;
        if (s.Lives > 0)
        {
            StartCave(s, s.CaveNo);
            return;
        }
        s.Phase = Phase.Over;
        s.Pt = 0;
        ended = true;
        overTicks = 0;
    }
}
