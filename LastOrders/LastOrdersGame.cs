using System.Diagnostics;
using Core;
using Core.Display;
using Core.Scores;
using Core.Sounds;
using LastOrders.Bits;

namespace LastOrders;

/// <summary>
/// Last Orders, episode one: an original comedy space adventure. Pim, the cook at the Greasy Moon
/// diner, gets past the jelly pirates who took it over: walk with the stick, hold Blue for the
/// verb ring (LOOK, TAKE, USE, TALK), Red for pockets, Green to do it. Deaths are jokes that rewind;
/// the score is tips. Yellow pauses, and the pause screen sells a hint for $1. Runs in fixed 60-a-second
/// ticks timed by a clock.
/// </summary>
public sealed class LastOrdersGame : IPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed, IPauseHint
{
    private const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;

    private readonly Func<double> clockMs;
    private readonly Canvas canvas = new();
    private readonly Random fx;
    private double lastMs = double.NaN, accumulatedMs;
    private Pad held, seen;
    private (bool R, bool G, bool B) lightsShown = (true, true, true);
    private int lightsAt = -100, tick, polkaAt = -1, polkaBar;

    public LastOrdersGame(Func<double>? clockMs = null, int? seed = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        var s = seed ?? Environment.TickCount;
        fx = new Random(s ^ 0x5eed);
        World = new World(s) { Sound = Sounds.Play };
    }

    public World World { get; }

    /// <summary>The last frame's mean brightness, 0..255, for the sim's power check.</summary>
    public float FrameMean { get; private set; }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "lastorders-ep1";
    public string HighScoreTitle => "LAST ORDERS";

    /// <summary>Tips count most; a quicker finish breaks ties.</summary>
    public int FinalScore => World.Tips * 100 + Math.Max(0, 900 - (int)World.T);

    public string HintLabel => "BLUE: HINT $1";

    public void TakeHint() => World.Hint();

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var b = console.ReadButtons();
        held = new Pad
        {
            L = stick.IsLeft(), R = stick.IsRight(), U = stick.IsUp(), D = stick.IsDown(),
            Green = b.IsGreenPushed(), Blue = b.IsBluePushed(), Red = b.IsRedPushed(),
        };
        // A press shorter than a tick still counts once.
        seen.L |= held.L;
        seen.R |= held.R;
        seen.Green |= held.Green;
        seen.Red |= held.Red;
        seen.Blue |= held.Blue;
        Lights(console);
    }

    private void Lights(IPlayerConsole console)
    {
        var w = World;
        (bool R, bool G, bool B) want = w.Dead != null || w.Won
            ? (false, w.Msg != null && tick / 20 % 2 == 0, false)
            : (w.Inv.Count > 0, w.Msg != null || w.InvOpen || w.Near() != null, true);
        if (want == lightsShown && tick - lightsAt < TicksPerSecond / 2) return;
        console.LightButtons(red: want.R, green: want.G, blue: want.B, yellow: false);
        lightsShown = want;
        lightsAt = tick;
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
        tick++;
        var pad = held;
        pad.L |= seen.L;
        pad.R |= seen.R;
        pad.Green |= seen.Green;
        pad.Red |= seen.Red;
        pad.Blue |= seen.Blue;
        seen = default;
        World.Step(pad);
        Polka();
        if (World.Finished && State == GameOverState.None) State = GameOverState.Player1Wins;
    }

    /// <summary>The jukebox plays a bar at a time while it's on and Pim is in the dining room, so it stops within a bar.</summary>
    private void Polka()
    {
        var w = World;
        if (!(w.Juke && w.Room == 1 && w.Dead == null && w.Iris == null))
        {
            polkaAt = -1;
            return;
        }
        if (polkaAt >= 0 && tick < polkaAt) return;
        Sfx.Play(Sounds.Polka[polkaBar++ % Sounds.Polka.Length], 0.5f);
        polkaAt = tick + 48;
    }

    public void Draw(IDisplay display)
    {
        Art.Draw(World, canvas, fx);
        FrameMean = canvas.Flush(display);
    }

    /// <summary>For tests: the frame as last drawn.</summary>
    public Canvas Frame => canvas;
}

/// <summary>The game's chip sounds, by the names <see cref="World"/> uses.</summary>
public static class Sounds
{
    private static Sound T(Wave w, double f0, double f1, double s, float v, double attack = 0.003, double fade = 1) => Sound.Tone(w, f0, f1, s, v, attack, fade);

    private static readonly Dictionary<string, (Sound S, float Gain)> ByName = new()
    {
        ["pick"] = (Sfx.Pickup, 0.4f),
        ["tip"] = (Sfx.Coin, 0.35f),
        ["die"] = (Sound.Notes("C5:0.8 G4:0.8 C4:3", 0.15, Wave.Square, 0.22f, 0.9).Named("lo-die"), 0.5f),
        ["ding"] = (T(Wave.Triangle, 1760, 1760, 0.7, 0.2f, 0.002, 1.5).Named("lo-ding"), 0.5f),
        ["tick"] = (T(Wave.Square, 1500, 1500, 0.012, 0.12f).Named("lo-tick"), 0.15f),
        ["glorb"] = (T(Wave.Triangle, 150, 80, 0.25, 0.3f).Named("lo-glorb"), 0.5f),
        ["gulp"] = (T(Wave.Triangle, 300, 90, 0.12, 0.3f).Then(T(Wave.Triangle, 200, 60, 0.2, 0.3f)).Named("lo-gulp"), 0.5f),
        ["spit"] = (T(Wave.Square, 500, 140, 0.15, 0.2f).Named("lo-spit"), 0.4f),
        ["hiss"] = (Sound.Noise(0.5, 7000, 4000, 0.15f, 0.01, 1).Named("lo-hiss"), 0.4f),
        ["klax"] = (T(Wave.Square, 440, 330, 0.25, 0.2f).Then(Sound.Silence(0.05)).Then(T(Wave.Square, 440, 330, 0.25, 0.2f)).Named("lo-klax"), 0.45f),
        ["rew"] = (T(Wave.Saw, 180, 1400, 0.4, 0.15f).Named("lo-rewind"), 0.4f),
        ["open"] = (Sound.Noise(0.3, 3000, 1000, 0.12f).With(T(Wave.Triangle, 220, 330, 0.3, 0.2f)).Named("lo-open"), 0.4f),
        ["bad"] = (Sfx.Error, 0.3f),
        ["growl"] = (T(Wave.Saw, 90, 60, 0.5, 0.25f, 0.02, 0.6).Named("lo-growl"), 0.5f),
        ["fizz"] = (Sound.Noise(1.2, 6000, 2500, 0.15f, 0.01, 1.2).Named("lo-fizz"), 0.45f),
        ["boing"] = (T(Wave.Triangle, 200, 600, 0.25, 0.3f).Named("lo-boing"), 0.45f),
    };

    public static void Play(string name)
    {
        if (ByName.TryGetValue(name, out var s)) Sfx.Play(s.S, s.Gain);
    }

    private static readonly int[] Melody = { 523, 659, 784, 659, 587, 698, 880, 698, 523, 659, 784, 1047, 988, 784, 587, 0 };
    private static readonly int[] Bass = { 131, 196, 131, 196, 147, 220, 147, 220, 131, 196, 131, 196, 98, 196, 147, 196 };

    /// <summary>The jukebox's one song, an original oom-pah polka, as four bars of four steps.</summary>
    public static readonly Sound[] Polka = Enumerable.Range(0, 4).Select(bar =>
    {
        Sound? s = null;
        for (var i = bar * 4; i < bar * 4 + 4; i++)
        {
            var step = T(Wave.Triangle, Bass[i], Bass[i], 0.2, 0.22f, 0.003, 1.5);
            if (Melody[i] > 0) step = step.With(T(Wave.Square, Melody[i], Melody[i], 0.14, 0.08f));
            if (i % 2 == 1) step = step.With(T(Wave.Square, Bass[i] * 2.5, Bass[i] * 2.5, 0.06, 0.05f));
            s = s == null ? step : s.Then(step);
        }
        return s!.Named($"lo-polka-{bar}");
    }).ToArray();
}
