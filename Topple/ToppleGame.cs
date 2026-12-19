using System.Diagnostics;
using Core;
using Core.Display;
using Core.Scores;
using Core.Sounds;
using Topple.Bits;

namespace Topple;

/// <summary>
/// Topple: Ridgeback, a silverback gorilla the size of a tower, wrecks a city block at night. Climb a
/// tower (push into it and the gorilla hugs the corner) and punch a whole floor out: everything above
/// topples away from the punch, smashing what it falls through, and can cut the next tower down too.
/// Tanks, searchlight helicopters and window gunners dim the glowing silver back (its health);
/// rooftop transformers restore it. Flatten the block before sunrise for the next, taller one.
///
/// Stick walks and climbs. Red punches (stick up: overhead, stick down: into the roof). Green jumps,
/// or kicks off a wall. Blue roars: a ring that downs helicopters and cracks blocks, for 15 glow.
/// Yellow pauses, as everywhere.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public sealed class ToppleGame : IPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = City.TicksPerSecond;
    private const double TickMs = 1000.0 / TicksPerSecond;

    private readonly Func<double> clockMs;
    private readonly List<CityEvent> events = new();
    private readonly View view;
    private double lastMs = double.NaN, accumulatedMs;
    private readonly MusicLoop music = new();
    private int endIn = -1;

    // Input, latched between frames and used on the next tick.
    private int dx, dy;
    private bool punchTap, jumpTap, roarTap, redWas, greenWas, blueWas;
    private (bool R, bool G, bool B) lightsShown = (true, true, true);
    private int lightsWrittenAt = -100;

    public ToppleGame(Func<double>? clockMs = null, int? seed = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        var s = seed ?? Environment.TickCount;
        City = new City(s);
        view = new View(new Random(s + 1));
    }

    /// <summary>The world, for tests and tools.</summary>
    public City City { get; }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "topple-1p";
    public string HighScoreTitle => "TOPPLE";
    public int FinalScore => City.Score;

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        dy = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        bool red = buttons.IsRedPushed(), green = buttons.IsGreenPushed(), blue = buttons.IsBluePushed();
        if (red && !redWas) punchTap = true;
        if (green && !greenWas) jumpTap = true;
        if (blue && !blueWas) roarTap = true;
        redWas = red; greenWas = green; blueWas = blue;

        // Red: punch. Green: can jump. Blue: the roar is ready. Written only when they change, or twice a second.
        var c = City;
        var a = c.Ape;
        var live = !c.Over && !c.Clearing;
        var lights = (live, live && a.State != ApeState.Air, live && a.RoarCd <= 0 && a.Glow > 15);
        if (lights == lightsShown && c.Tick - lightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Item1, green: lights.Item2, blue: lights.Item3, yellow: false);
        lightsShown = lights;
        lightsWrittenAt = c.Tick;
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
        PlayMusic();
    }

    /// <summary>Faster as sunrise nears; silent once the night is over.</summary>
    private void PlayMusic()
    {
        if (!City.Over) music.Play(ToppleMusic.Stomp, City.Clearing ? 0 : ToppleMusic.Pace(City.NightDone));
    }

    private void Tick()
    {
        events.Clear();
        var input = new CityInput { Dx = dx, Dy = dy, Punch = punchTap, Jump = jumpTap, Roar = roarTap };
        punchTap = jumpTap = roarTap = false;
        City.Step(input, events);
        view.Tick(City, events);
        if (City.Over && endIn < 0) endIn = 240;
        if (endIn > 0 && --endIn == 0 && State == GameOverState.None) State = GameOverState.EndOfGame;
    }

    public void Draw(IDisplay display) => view.Draw(display, City);
}
