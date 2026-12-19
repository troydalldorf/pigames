using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Scores;
using Core.Sounds;
using MetroRush.Bits;

namespace MetroRush;

/// <summary>
/// Metro Rush: an endless three-lane subway run, drawn as a lit 3D scene (see <see cref="View"/>).
/// The stick changes lane, Up or Green jumps hurdles, Down or Blue slides under gates. Trains park in
/// lanes or come at you with their headlights on; their rails pulse blue before they arrive. Coins in a
/// row raise a multiplier, cutting out of a lane just as a train passes pays a near miss (with a beat of
/// slow motion), and three hits end the run. The line runs through tunnels, over the city and through
/// a station, getting faster all the way.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public sealed class MetroRushGame : IPlayableGameElement, IHighScoreGame, IDisposable, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int EndTicks = 300, NearSlowTicks = 17, CrashSlowTicks = 21;
    private const float SlowFactor = 0.35f;

    private static readonly Color Gold = Color.FromArgb(255, 205, 80), Teal = Color.FromArgb(60, 240, 190), Coral = Color.FromArgb(255, 90, 70);

    private readonly Func<double> clockMs;
    private readonly MetroAudio? audio;
    private readonly Random dice;
    private readonly int best;
    private readonly MusicLoop music = new();
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, overAt = -1, slowTicks;
    private bool started, wasLeft, wasRight, wasUp, wasDown, wasGreen, wasBlue;
    private RunInput pending;
    private bool greenTap;

    public MetroRushGame() : this(true) { }

    internal MetroRushGame(bool sound, Func<double>? clockMs = null, int? seed = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        var s = seed ?? Random.Shared.Next();
        Run = new Run(s);
        dice = new Random(s ^ 0x5a5a);
        best = HighScoreTable.Load(HighScoreKey).Entries.FirstOrDefault()?.Score ?? 0;
        if (sound) audio = MetroAudio.Open();
    }

    internal Run Run { get; }
    internal View View { get; } = new();
    /// <summary>Lets the autopilot play (the sim uses it). Fumble is its chance of ignoring a hazard.</summary>
    internal bool Autopilot { get; set; }
    internal double Fumble { get; set; }
    internal bool Playing => started && overAt < 0;

    public string HighScoreKey => "metro-rush-1p";
    public string HighScoreTitle => "METRO RUSH";
    public int FinalScore => Run.Score;
    public GameOverState State { get; private set; } = GameOverState.None;

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        bool left = stick.IsLeft(), right = stick.IsRight(), up = stick.IsUp(), down = stick.IsDown();
        bool green = buttons.IsGreenPushed(), blue = buttons.IsBluePushed();
        if (left && !wasLeft) pending.Left = true;
        if (right && !wasRight) pending.Right = true;
        if ((up && !wasUp) || (green && !wasGreen)) pending.Jump = true;
        if ((down && !wasDown) || (blue && !wasBlue)) pending.Slide = true;
        if (green && !wasGreen) greenTap = true;
        (wasLeft, wasRight, wasUp, wasDown, wasGreen, wasBlue) = (left, right, up, down, green, blue);
    }

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - TickMs;
        // The cabinet stops calling Update while its pause menu is open; don't race to catch up.
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var ticks = (int)(accumulatedMs / TickMs);
        accumulatedMs -= ticks * TickMs;
        for (var i = 0; i < Math.Min(ticks, 8); i++) Tick();
        // Softer on the title; a crash slows the runner but not the band.
        var cruising = Math.Min(Bits.Run.MaxSpeed, Bits.Run.StartSpeed + Run.Dist / 150);
        if (overAt < 0) music.Play(MetroMusic.Groove, MetroMusic.Pace(cruising, Bits.Run.StartSpeed, Bits.Run.MaxSpeed), started ? 0.6f : 0.4f);
    }

    private void Tick()
    {
        tick++;
        var dt = 1f / TicksPerSecond;
        if (!started)
        {
            View.Step(Run, dt);
            if (greenTap || pending.Jump || Autopilot) started = true;
            pending = default;
            greenTap = false;
            return;
        }
        if (overAt >= 0)
        {
            View.Step(Run, dt);
            var waited = tick - overAt;
            if ((greenTap && waited > 60) || waited >= EndTicks) State = GameOverState.EndOfGame;
            pending = default;
            greenTap = false;
            return;
        }
        if (slowTicks > 0)
        {
            slowTicks--;
            dt *= SlowFactor;
        }
        var input = Autopilot ? Bits.Autopilot.Decide(Run, dice, Fumble) : pending;
        pending = default;
        greenTap = false;
        Run.Tick(dt, input);
        View.React(Run);
        View.Step(Run, dt);
        foreach (var e in Run.Events) Play(e);
        if (Run.Out) overAt = tick;
    }

    private void Play(RunEvent e)
    {
        switch (e)
        {
            case RunEvent.Lane: Sfx.PlayVaried(Sfx.Swish, 0.6f); break;
            case RunEvent.Jump: Sfx.Play(Sfx.Jump, 0.8f); break;
            case RunEvent.Land: Sfx.Play(Sfx.Land, 0.6f); break;
            case RunEvent.Slide: Sfx.Play(Sfx.Skid, 0.6f, 1.3f); break;
            case RunEvent.Coin: Sfx.Play(Sfx.Coin, 0.7f, 1 + 0.06f * (Run.Mult - 1)); break;
            case RunEvent.Near:
                slowTicks = NearSlowTicks;
                Sfx.Play(Sfx.Bonus, 0.7f);
                audio?.Pass(Run.NearSide);
                break;
            case RunEvent.Horn: audio?.Horn(); break;
            case RunEvent.Crash:
                slowTicks = CrashSlowTicks;
                Sfx.Play(Sfx.Crash, 0.8f);
                break;
            case RunEvent.Out: Sfx.Play(Sfx.Die); break;
            case RunEvent.Section: Sfx.Play(Sfx.Whoosh, 0.5f); break;
        }
    }

    public void Draw(IDisplay display)
    {
        View.Render(Run, showRunner: overAt < 0 || tick - overAt < 20);
        var v = View;
        if (!started)
        {
            v.Dim(0.55f);
            v.TextCentered(9, "METRO", Teal, 2);
            v.TextCentered(21, "RUSH", Gold, 2);
            v.TextCentered(35, "< > CHANGE LANE", Color.White);
            v.TextCentered(42, "UP JUMP DN SLIDE", Color.White);
            if ((tick >> 4 & 1) == 0) v.TextCentered(51, "GREEN TO RUN", Teal);
            v.TextCentered(58, "BEST " + best, Gold);
        }
        else
        {
            for (var i = 0; i < Math.Max(0, Run.Lives); i++)
            {
                v.Set(2 + i * 4, 2, Coral); v.Set(3 + i * 4, 2, Coral);
                v.Set(2 + i * 4, 3, Coral); v.Set(3 + i * 4, 3, Coral);
            }
            v.TextRight(1, Run.Score.ToString(), Gold);
            if (Run.Mult > 1) v.Text(2, 7, "X" + Run.Mult, Teal);
            v.DrawPops();
            if (overAt >= 0 && tick - overAt > 20)
            {
                v.Panel(14, 52);
                v.TextCentered(17, "GAME OVER", Coral);
                var score = Run.Score.ToString();
                v.TextCentered(26, score, Color.White, score.Length <= 6 ? 2 : 1);
                v.TextCentered(39, "BEST " + Math.Max(best, Run.Score), Gold);
                v.TextCentered(46, Run.Dist.ToString("0") + " M", Color.FromArgb(150, 160, 180));
            }
        }
        v.Blit(display);
    }

    public void Dispose() => audio?.Dispose();
}
