using System.Diagnostics;
using Core;
using Core.Display;
using Core.Inputs;
using Core.Scores;
using Counterfire.Bits;

namespace Counterfire;

public enum CounterfireMode { Waves, Cpu, Versus }

/// <summary>
/// Counterfire: a two-sided city defence duel. Each player guards four cities and three silos along
/// their own edge. Fire with the crosshair on your side of the midline and an interceptor bursts
/// there; fire with it past the midline and a strike heads for the enemy city or silo under it.
/// Bursts set off any strike they touch, so one good shot can take out a salvo.
///
/// Stick moves the crosshair (slow at first, faster while held). Red, Green and Blue fire the left,
/// centre and right silos, as each player sees them. Yellow pauses, as everywhere. Silo buttons are lit
/// while loaded, blink on the last missile and go dark when empty or knocked out; all three strobe
/// when a strike is about to hit your last city. Drone powers (Split, Flak, Rebuild) work by
/// themselves, so they need no button.
///
/// Waves: pure defence for one player, for high scores. CPU: the duel against the computer, which
/// sharpens up each time it loses a round. 2P: the duel, best of three rounds.
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public sealed class CounterfireGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    private const double TickMs = 1000.0 / Duel.TicksPerSecond;

    private readonly CounterfireMode mode;
    private readonly Func<double> clockMs;
    private readonly List<Ev> events = new();
    private readonly View view;
    private readonly PlayerInput[] inputs = { new(), new() };
    private readonly bool[][] was = { new bool[3], new bool[3] };
    private readonly Cpu? cpu;
    private readonly (bool R, bool G, bool B)[] lightsShown = { (true, true, true), (true, true, true) };
    private readonly int[] lightsWrittenAt = { -100, -100 };
    private double lastMs = double.NaN, accumulatedMs;
    private int endIn = -1;

    public CounterfireGame(CounterfireMode mode = CounterfireMode.Waves, Func<double>? clockMs = null, int? seed = null)
    {
        this.mode = mode;
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        var s = seed ?? Environment.TickCount;
        Duel = new Duel(mode switch { CounterfireMode.Cpu => Mode.Cpu, CounterfireMode.Versus => Mode.Versus, _ => Mode.Waves }, s);
        view = new View(new Random(s + 1));
        if (mode == CounterfireMode.Cpu) cpu = new Cpu(1, 1, s + 2);
    }

    /// <summary>The rules and board, for tests and tools.</summary>
    public Duel Duel { get; }

    /// <summary>The last frame's mean brightness, for the sim's power check.</summary>
    public float FrameMean => view.Mean;

    /// <summary>How sharp the computer player is now (0 rookie, 1 veteran, 2 ace), or -1 with no computer.</summary>
    public int CpuLevel => cpu?.Level ?? -1;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => mode switch { CounterfireMode.Waves => "counterfire-1p", CounterfireMode.Cpu => "counterfire-cpu", _ => "counterfire-2p" };
    public string HighScoreTitle => "COUNTERFIRE";
    public int FinalScore => mode == CounterfireMode.Waves ? Duel.Score : 0;

    public void HandleInput(IPlayerConsole console) => Read(0, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        // The far player's stick is turned round, so it moves their crosshair the way they push it.
        if (mode == CounterfireMode.Versus) Read(1, new PlayerConsoleInversionDecorator(console));
    }

    /// <summary>
    /// Reads a stick and the three silo buttons. Buttons go by the player's own left and right: the
    /// far player's left silo is on the right of the screen.
    /// </summary>
    private void Read(int side, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        var inp = inputs[side];
        inp.Dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        inp.Dy = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        var down = new[] { buttons.IsRedPushed(), buttons.IsGreenPushed(), buttons.IsBluePushed() };
        for (var b = 0; b < 3; b++)
        {
            if (down[b] && !was[side][b]) inp.Fire[ScreenSilo(side, b)] = true;
            was[side][b] = down[b];
        }
        Light(side, console);
    }

    /// <summary>Which silo on screen a player's button fires: Red is their left, Green the centre, Blue their right.</summary>
    public static int ScreenSilo(int side, int button) => side == 1 ? 2 - button : button;

    private void Light(int side, IPlayerConsole console)
    {
        var d = Duel;
        var sd = d.Sides[side];
        var tick = d.Tick;
        var on = d.Phase == Phase.Play;
        (bool R, bool G, bool B) lights;
        if (on && LastCityThreatened(side))
        {
            var flip = tick / 6 % 2 == 0;
            lights = (flip, !flip, flip);
        }
        else
        {
            bool Lit(int button)
            {
                var q = sd.Silos[ScreenSilo(side, button)];
                if (!on || q.Down > 0 || q.Ammo <= 0) return false;
                return q.Ammo > 1 || tick / 10 % 2 == 0;
            }
            lights = (Lit(0), Lit(1), Lit(2));
        }
        if (lights == lightsShown[side] && tick - lightsWrittenAt[side] < Duel.TicksPerSecond / 2) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: lights.B, yellow: false);
        lightsShown[side] = lights;
        lightsWrittenAt[side] = tick;
    }

    private bool LastCityThreatened(int side)
    {
        var sd = Duel.Sides[side];
        if (sd.Cities != 1) return false;
        var last = Duel.StructOfCity(Array.IndexOf(sd.City, true));
        return Duel.Missiles.Any(m => m.Strike && m.Side != side && m.Target == last && Math.Abs(m.Y - Duel.Base(side)) < 14);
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
        cpu?.Think(Duel, inputs[1]);
        Duel.Step(inputs, events);
        foreach (var inp in inputs) inp.ClearTaps();
        view.Tick(Duel, events);
        foreach (var e in events)
            if (e.Kind == EvKind.RoundWon && cpu != null && e.Side == 0) cpu.Level = Math.Min(2, cpu.Level + 1);

        if (Duel.Over && endIn < 0) endIn = mode == CounterfireMode.Waves ? 200 : 330;
        if (endIn > 0 && --endIn == 0 && State == GameOverState.None)
            State = mode == CounterfireMode.Waves ? GameOverState.EndOfGame : Duel.Winner == 0 ? GameOverState.Player1Wins : GameOverState.Player2Wins;
    }

    public void Draw(IDisplay display) => view.Draw(display, Duel);
}
