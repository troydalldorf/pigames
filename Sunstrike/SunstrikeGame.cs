using System.Diagnostics;
using Core;
using Core.Display;
using Core.Scores;
using Core.Sounds;
using Sunstrike.Bits;

namespace Sunstrike;

/// <summary>
/// Sunstrike: a behind-the-jet air combat game in pseudo-3D. The sea and sky are drawn pixel by pixel
/// from the camera, so the whole horizon rolls as the jet banks. Stage 1, Sunset Strait: waves of
/// fighters and gunboats, mid-air refuelling, a boss bomber, then a landing on the carrier.
///
/// Stick flies (up climbs). Red, held, fires the guns. Green fires missiles at everything locked on
/// (up to four; targets lock by staying near the gunsight). Blue does a barrel roll that shakes off
/// missiles. Yellow pauses, as everywhere. Three jets; one hit downs a jet.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public sealed class SunstrikeGame : IPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = Flight.TicksPerSecond;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int EndTicks = 200;

    private readonly Func<double> clockMs;
    private readonly List<FlightEvent> events = new();
    private readonly View view;
    private double lastMs = double.NaN, accumulatedMs;
    private int endIn = -1, gunSoundAt = -100, lockSoundAt = -100;

    // Input, latched between frames and used on the next tick.
    private int dx, dy;
    private bool gun, missileTap, rollTap, missileWas, rollWas;
    private (bool R, bool G, bool B, bool Y) lightsShown = (true, true, true, true);
    private int lightsWrittenAt = -100;

    public SunstrikeGame(Func<double>? clockMs = null, int? seed = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        var s = seed ?? Environment.TickCount;
        Flight = new Flight(s);
        view = new View(new Random(s + 1));
    }

    /// <summary>The world, for tests and tools.</summary>
    public Flight Flight { get; }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "sunstrike-1p";
    public string HighScoreTitle => "SUNSTRIKE";
    public int FinalScore => Flight.Score;

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        dy = stick.IsUp() ? 1 : stick.IsDown() ? -1 : 0;
        gun = buttons.IsRedPushed();
        var missile = buttons.IsGreenPushed();
        var roll = buttons.IsBluePushed();
        if (missile && !missileWas) missileTap = true;
        if (roll && !rollWas) rollTap = true;
        missileWas = missile;
        rollWas = roll;

        // Red: guns. Green: missiles, flashing when something's locked. Blue: the roll is ready.
        // All four strobe when a missile is closing in. Written only when they change, or twice a second.
        var f = Flight;
        var tick = f.Tick;
        var on = f.Flying && f.Stage != Stage.Intro;
        var warn = on && f.EnemyShots.Any(s => s.Missile && s.Z - f.T < 70);
        (bool R, bool G, bool B, bool Y) lights = warn
            ? (tick / 6 % 2 == 0, tick / 6 % 2 == 1, tick / 6 % 2 == 0, tick / 6 % 2 == 1)
            : (on, on && f.Missiles > 0 && (f.LockCount == 0 || tick / 5 % 2 == 0), on && f.RollCool == 0, false);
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
        var input = new FlightInput { Dx = dx, Dy = dy, Gun = gun, Missile = missileTap, Roll = rollTap };
        missileTap = rollTap = false;
        if (!Flight.Over) Flight.Step(input, events);
        else Flight.Tick++;
        foreach (var e in events) PlaySound(e);
        view.Tick(Flight, events);
        if (Flight.Over && endIn < 0) endIn = Flight.Stage == Stage.Lost ? EndTicks : 120;
        if (endIn > 0 && --endIn == 0 && State == GameOverState.None) State = GameOverState.EndOfGame;
    }

    private void PlaySound(FlightEvent e)
    {
        var tick = Flight.Tick;
        switch (e.Kind)
        {
            case Ev.Gun when tick - gunSoundAt >= 6: gunSoundAt = tick; Sfx.PlayVaried(Sfx.Shoot, 0.4f); break;
            case Ev.PlayerMissile: Sfx.Play(Sfx.Launch, 0.6f); break;
            case Ev.Locked when tick - lockSoundAt >= 20: lockSoundAt = tick; Sfx.Play(Sfx.Tick, 0.8f, 1.4f); break;
            case Ev.Kill: Sfx.PlayVaried(Sfx.Explosion, 0.6f); break;
            case Ev.BoatKill: Sfx.PlayVaried(Sfx.SmallExplosion, 0.8f); break;
            case Ev.Damage: Sfx.PlayVaried(Sfx.Hit, 0.4f); break;
            case Ev.ShotDown: Sfx.Play(Sfx.Pop, 0.6f); break;
            case Ev.BossBlast: Sfx.PlayVaried(Sfx.SmallExplosion, 0.6f); break;
            case Ev.BossDown: Sfx.Play(Sfx.BigExplosion); break;
            case Ev.BossEscaped: Sfx.Play(Sfx.PowerDown); break;
            case Ev.PlayerHit: Sfx.Play(Sfx.Die); break;
            case Ev.Respawn: Sfx.Play(Sfx.Spawn, 0.7f); break;
            case Ev.EnemyMissile: Sfx.Play(Sfx.Warning, 0.6f); break;
            case Ev.Flak: Sfx.Play(Sfx.EnemyShot, 0.5f); break;
            case Ev.Refuel: Sfx.Play(Sfx.Pickup); break;
            case Ev.Roll: Sfx.Play(Sfx.Whoosh, 0.7f); break;
            case Ev.Touchdown: Sfx.Play(Sfx.BigClear); break;
            case Ev.WaveOff: Sfx.Play(Sfx.Error); break;
            case Ev.HookSpark when tick % 9 == 0: Sfx.Play(Sfx.Scrape, 0.8f); break;
        }
    }

    public void Draw(IDisplay display) => view.Draw(display, Flight);
}
