using System.Diagnostics;
using System.Drawing;
using Cinderdeep.Bits;
using Core;
using Core.Display;
using Core.Scores;

namespace Cinderdeep;

public enum CinderdeepMode
{
    /// <summary>One tinker, the whole screen, three lives, as deep as you can go.</summary>
    Solo,
    /// <summary>Two tinkers in copies of the same caves, a half-screen each facing its seat. First through three portals wins.</summary>
    Race,
}

/// <summary>
/// Cinderdeep: a falling-sand cave crawl where every LED is a simulated grain. The stick walks and aims.
/// Green jumps, and held in the air it hovers on a fuel bar that refills on the ground. Blue casts a
/// spark that blasts dirt, wood and sand and lights anything that burns. Red works the flask: held when
/// empty it scoops up liquid or powder, held when full it pours it out. Reach the portal in each cave.
///
/// Solo: three lives; dying restarts the same cave with the gold you entered it with. The score is gold
/// plus 100 for every cave cleared. Race: dying just restarts your cave; the first to clear three wins.
///
/// Runs in fixed 30-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public class CinderdeepGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 30;
    public const int StartLives = 3;
    public const int RaceCaves = 3;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int GameOverTicks = 150, RaceEndTicks = 150, RaceAutoRetry = 90;

    private readonly CinderdeepMode mode;
    private readonly Func<double> clockMs;
    private readonly Seat[] seats;
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, endedAt = -1, winner = -1;

    private sealed class Seat
    {
        public World World = null!;
        public CaveView View = null!;
        public TinkerInput Input;
        public bool WasDead;
        public (bool R, bool G, bool B) LightsShown;
        public int LightsWrittenAt = -999;
    }

    public CinderdeepGame(CinderdeepMode mode = CinderdeepMode.Solo, Func<double>? clockMs = null, int? seed = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        var s = seed ?? Environment.TickCount;
        var count = mode == CinderdeepMode.Race ? 2 : 1;
        seats = new Seat[count];
        for (var i = 0; i < count; i++)
            seats[i] = new Seat { World = new World(s), View = new CaveView(count == 2 ? 32 : 64) };
        Lives = StartLives;
    }

    private bool Race => mode == CinderdeepMode.Race;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "cinderdeep-1p";
    public string HighScoreTitle => "CINDERDEEP";
    /// <summary>The race has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => Race ? 0 : Score(seats[0].World);
    public int Lives { get; private set; }
    public int Ticks => tick;
    public int Winner => winner;
    public World WorldOf(int seat) => seats[seat].World;
    public CaveView ViewOf(int seat) => seats[seat].View;

    public static int Score(World w) => w.Gold + 100 * w.CavesCleared;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(seats[0], console);

    /// <summary>Player 2's half faces them, so their stick needs no turning round.</summary>
    public void Handle2PInput(IPlayerConsole console)
    {
        if (Race) Read(seats[1], console);
    }

    private void Read(Seat s, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var b = console.ReadButtons();
        s.Input = new TinkerInput(stick.IsLeft(), stick.IsRight(), stick.IsUp(), stick.IsDown(),
            b.IsGreenPushed(), b.IsBluePushed(), b.IsRedPushed());

        // Green: can jump or hover. Blue: a spark is ready. Red: the flask holds something.
        // Written only when they change (each write is a slow I2C transfer), or every half second.
        var p = s.World.P;
        var on = !p.Dead && s.World.Clearing == 0 && endedAt < 0;
        var lights = (R: on && p.FlaskCount > 0, G: on && (p.Grounded || p.Fuel > 0), B: on && p.Cooldown == 0);
        if (lights == s.LightsShown && tick - s.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: lights.B, yellow: false);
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
        for (var i = 0; i < Math.Min(ticks, 8); i++) Tick();
    }

    private void Tick()
    {
        tick++;
        foreach (var s in seats)
        {
            var w = s.World;
            w.Tick(endedAt >= 0 ? default : s.Input);
            s.View.Follow(w);
            if (w.P.Dead && !s.WasDead && !Race) Lives--;
            s.WasDead = w.P.Dead;
            if (!w.P.Dead || endedAt >= 0) continue;
            if (Race)
            {
                if (w.RetryRequested || w.P.DeadTicks > RaceAutoRetry) w.Restart();
            }
            else if (Lives > 0 && w.RetryRequested) w.Restart();
            else if (Lives <= 0 && w.P.DeadTicks > 30) endedAt = tick;
        }

        if (Race && endedAt < 0)
        {
            var done = seats.Select((s, i) => (s, i)).Where(x => x.s.World.CavesCleared >= RaceCaves).ToList();
            if (done.Count > 0)
            {
                winner = done[0].i;
                endedAt = tick;
            }
        }

        if (endedAt < 0 || State != GameOverState.None) return;
        if (!Race && tick - endedAt > GameOverTicks) State = GameOverState.EndOfGame;
        if (Race && tick - endedAt > RaceEndTicks) State = winner == 0 ? GameOverState.Player1Wins : GameOverState.Player2Wins;
    }

    // ---------- Drawing ----------

    private static readonly Color LifeOn = Color.FromArgb(71, 215, 255), LifeOff = Color.FromArgb(20, 40, 56);
    private static readonly Color Win = Color.FromArgb(255, 210, 63), Lose = Color.FromArgb(200, 120, 140), Hint = Color.FromArgb(200, 190, 210);

    public void Draw(IDisplay display)
    {
        for (var i = 0; i < seats.Length; i++)
        {
            var s = seats[i];
            var view = Race ? new SeatView(display, i, true) : (IDisplay)display;
            var w = s.World;
            s.View.Draw(view, w, Race ? $"{w.CavesCleared}/{RaceCaves}" : null);
            var h = view.Height;
            if (!Race)
                for (var k = 0; k < StartLives; k++)
                {
                    view.SetPixel(1 + k * 2, 4, k < Lives ? LifeOn : LifeOff);
                }
            if (endedAt >= 0)
            {
                if (Race) s.View.Banner(view, i == winner ? "YOU WIN" : "YOU LOSE", h / 2 + 1, i == winner ? Win : Lose);
                else s.View.Banner(view, "GAME OVER", h / 2 + 1, Lose);
            }
            else if (w.P.Dead && w.P.DeadTicks > World.RetryDelay && (Race || Lives > 0))
                s.View.Banner(view, "JUMP TO RETRY", h / 2 + 1, Hint);
        }
    }
}
