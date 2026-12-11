using System.Diagnostics;
using Core;
using Core.Display;
using Core.Scores;
using Lifeline.Bits;

namespace Lifeline;

/// <summary>
/// Lifeline: a night-time helicopter rescue. The ground is dark except where the helicopter's
/// searchlight, the base lamps and burning huts light it. Shoot the prison huts open, land near the
/// prisoners (or hover low and drop the ladder) to take up to eight aboard, and fly them home to the
/// pad. Tanks lob shells at you and the prisoners; once the alarm is up, jets come through.
///
/// Stick flies. Red, held, fires the guns (hold the stick down to aim low). Green turns round.
/// Blue, held, lowers the ladder when low and slow. Yellow pauses, as everywhere.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public sealed class LifelineGame : IPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = Night.TicksPerSecond;
    private const double TickMs = 1000.0 / TicksPerSecond;

    private readonly Func<double> clockMs;
    private readonly List<NightEvent> events = new();
    private readonly View view;
    private double lastMs = double.NaN, accumulatedMs;
    private int endIn = -1;

    // Input, latched between frames and used on the next tick.
    private int dx, dy;
    private bool fire, ladder, turnTap, turnWas;
    private (bool R, bool G, bool B, bool Y) lightsShown = (true, true, true, true);
    private int lightsWrittenAt = -100;

    public LifelineGame(Func<double>? clockMs = null, int? seed = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        var s = seed ?? Environment.TickCount;
        Night = new Night(s);
        view = new View(new Random(s + 1));
    }

    /// <summary>The world, for tests and tools.</summary>
    public Night Night { get; }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "lifeline-1p";
    public string HighScoreTitle => "LIFELINE";
    public int FinalScore => Night.Score;

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        dy = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        fire = buttons.IsRedPushed();
        ladder = buttons.IsBluePushed();
        var turn = buttons.IsGreenPushed();
        if (turn && !turnWas) turnTap = true;
        turnWas = turn;

        // Red: guns. Green flashes when prisoners wait behind you. Blue: the ladder can drop.
        // All four strobe when a jet is coming at you. Written only when they change, or twice a second.
        var n = Night;
        var tick = n.Tick;
        var on = n.Flying;
        (bool R, bool G, bool B, bool Y) lights = n.JetInbound
            ? (tick / 6 % 2 == 0, tick / 6 % 2 == 1, tick / 6 % 2 == 0, tick / 6 % 2 == 1)
            : (on, on && (!n.WaitingBehind || tick / 10 % 2 == 0), n.CanLadder, false);
        if (lights == lightsShown && tick - lightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: lights.B, yellow: lights.Y);
        lightsShown = lights;
        lightsWrittenAt = tick;
    }

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - TickMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var ticks = (int)(accumulatedMs / TickMs);
        accumulatedMs -= ticks * TickMs;
        for (var i = 0; i < Math.Min(ticks, 8); i++) Tick();
    }

    private void Tick()
    {
        events.Clear();
        var input = new NightInput { Dx = dx, Dy = dy, Fire = fire, Ladder = ladder, Turn = turnTap };
        turnTap = false;
        Night.Step(input, events);
        view.Tick(Night, events);
        if (Night.Over && endIn < 0) endIn = Night.Won ? 330 : 200;
        if (endIn > 0 && --endIn == 0 && State == GameOverState.None) State = GameOverState.EndOfGame;
    }

    public void Draw(IDisplay display) => view.Draw(display, Night);
}
