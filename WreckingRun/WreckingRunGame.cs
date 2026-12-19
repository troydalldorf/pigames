using System.Diagnostics;
using Core;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;
using WreckingRun.Bits;

namespace WreckingRun;

public enum WreckingRunMode
{
    /// <summary>One player, with the computer driving the second buggy.</summary>
    Solo,
    /// <summary>Two players, a cannon and a fast gun between them, sharing the spare buggies.</summary>
    Coop,
}

/// <summary>
/// Wrecking Run: an original top-down demolition game. Two armed buggies break into a base and knock
/// down its radar; every building stands on four posts and falls towards the side that loses both.
/// The whole base is on the panel, seen from above, so it reads from either seat. Stick drives (you
/// aim where you drive), Red fires (hold it to keep your aim), Green drops a charge, Blue swaps guns
/// with your partner. Raids repeat, mirrored and harder, until the spare buggies run out.
/// </summary>
public sealed partial class WreckingRunGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int BannerTicks = 200, ClearTicks = 280, EndTicks = 170, SparesPerRaid = 2;

    private enum Phase { Play, Clear, Ending }

    private readonly WreckingRunMode mode;
    private readonly Func<double> clockMs;
    private readonly Seat[] seats = { new(), new() };
    private readonly Bot partner = new(partner: true);
    private readonly MusicLoop music = new();
    private readonly DriverInput[] inputs = new DriverInput[2];
    private double lastMs = double.NaN, accumulatedMs;
    private Phase phase;
    private int tick, phaseTicks, banner = BannerTicks;

    public WreckingRunGame(WreckingRunMode mode = WreckingRunMode.Solo, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        random ??= new Random();
        Yard = new Yard(mode == WreckingRunMode.Solo, new Random(random.Next()));
        fx = new Random(random.Next());
        for (var i = 0; i < grain.Length; i++) grain[i] = fx.NextSingle();
    }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => mode == WreckingRunMode.Coop ? "wrecking-run-coop" : "wrecking-run-1p";
    public string HighScoreTitle => mode == WreckingRunMode.Coop ? "WRECKING 2P" : "WRECKING RUN";
    public int FinalScore => Yard.Score;

    // Read-only views, for tests and tools.
    public Yard Yard { get; }
    public int RaidsCleared { get; private set; }
    public int ClearBonus { get; private set; }
    public bool Playing => phase == Phase.Play;
    private bool TwoSeats => mode == WreckingRunMode.Coop;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(0, console);

    /// <summary>The far seat's stick is turned round, so pushing away from you moves you away from you.</summary>
    public void Handle2PInput(IPlayerConsole console)
    {
        if (TwoSeats) Read(1, new PlayerConsoleInversionDecorator(console));
    }

    private void Read(int id, IPlayerConsole console)
    {
        var s = seats[id];
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        s.Held.Dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        s.Held.Dy = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        s.Held.Fire = buttons.IsRedPushed();
        bool green = buttons.IsGreenPushed(), blue = buttons.IsBluePushed();
        // Presses wait for the next tick, so a quick tap between ticks still counts.
        if (green && !s.GreenWas) s.Held.Charge = true;
        if (blue && !s.BlueWas) s.Held.Swap = true;
        (s.GreenWas, s.BlueWas) = (green, blue);

        var me = Yard.Drivers[id];
        var live = phase == Phase.Play && me.Standing;
        var lights = (Red: live, Green: live && me.Charges > 0, Blue: live);
        if (lights == s.LightsShown && tick - s.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: false);
        s.LightsShown = lights;
        s.LightsWrittenAt = tick;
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
        for (var i = 0; i < Math.Min(ticks, 12); i++) Tick();
        if (phase != Phase.Ending) music.Play(WreckingRunMusic.Convoy, WreckingRunMusic.Pace(Yard.Levelled, Yard.Falls.Count > 0), 0.55f);
    }

    private void Tick()
    {
        tick++;
        StepFx();
        if (banner > 0) banner--;
        StepGuide();
        for (var i = 0; i < 2; i++)
        {
            inputs[i] = phase == Phase.Play ? seats[i].Held : default;
            seats[i].Held.Charge = seats[i].Held.Swap = false;
        }
        if (!TwoSeats && phase == Phase.Play) inputs[1] = partner.Decide(Yard, 1);
        // The yard keeps moving behind the banners, so dust settles and walls finish falling.
        Yard.Step(inputs);
        foreach (var e in Yard.Events) OnEvent(e);

        if (phase == Phase.Play)
        {
            if (Yard.Won) RaidCleared();
            else if (Yard.Over) (phase, phaseTicks) = (Phase.Ending, 0);
            if (phase == Phase.Ending) Audio.Play(Sfx.PowerDown, 0.6f);
            return;
        }
        phaseTicks++;
        if (phase == Phase.Clear && phaseTicks > ClearTicks)
        {
            Yard.Spares = Math.Min(Yard.MaxSpares, Yard.Spares + SparesPerRaid);
            Yard.Load(Yard.Raid + 1);
            ClearFx();
            (phase, banner) = (Phase.Play, BannerTicks);
            Audio.Play(Sfx.LevelUp, 0.5f);
        }
        if (phase == Phase.Ending && phaseTicks > EndTicks && State == GameOverState.None) State = GameOverState.EndOfGame;
    }

    private void RaidCleared()
    {
        RaidsCleared++;
        var seconds = Yard.RaidTicks / TicksPerSecond;
        // Wrecking more, saving everyone and being quick all pay.
        ClearBonus = Yard.Levelled * 20 + (Yard.Saved == Yard.PrisonerCount ? 1000 : 0) + Math.Max(0, 150 - seconds) * 10;
        Yard.Score += ClearBonus;
        (phase, phaseTicks) = (Phase.Clear, 0);
        Audio.Play(Sfx.BigClear, 0.6f);
    }

    private sealed class Seat
    {
        public DriverInput Held;
        public bool GreenWas, BlueWas;
        public (bool Red, bool Green, bool Blue) LightsShown;
        public int LightsWrittenAt = -100;
    }
}
