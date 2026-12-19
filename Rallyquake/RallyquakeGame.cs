using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Sounds;
using Rallyquake.Bits;

namespace Rallyquake;

public enum RallyquakeMode
{
    /// <summary>You at the bottom against the computer at the top.</summary>
    Solo,
    /// <summary>Two players, one at each end.</summary>
    Versus,
}

public enum CourtEvent { None, BlackHole, Bumpers, Wind, Shrink, Multiball }

/// <summary>
/// Rallyquake: Pong where the rally breaks the court. Every return heats the ball (faster, cyan to
/// white-hot) and at heat 8 it goes nova and splits in three. Hitting while moving puts spin on it.
/// Green smashes (timed), Blue dashes, Red quakes the court toward the opponent (3 charge pips),
/// Yellow loads a ghost shot that turns invisible mid-court (2 pips). Every 15 seconds a court
/// event runs for 9: black hole, bumpers, wind, shrink or multiball. First to 7.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public partial class RallyquakeGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed, IHoldYellowToPause
{
    public const int TicksPerSecond = 60;
    public const int WinningScore = 7;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int ServeTicks = 70, EventGap = 900, EventLength = 540, QuakeTicks = 90, ArmWindow = 8, WhiffTicks = 20;
    private const int DashCooldownTicks = 48, DashDistance = 12, OverTicks = 270;
    private const float HumanSpeed = 1.3f, BotSpeed = 1.05f, WhiffSpeed = 0.6f;

    private readonly RallyquakeMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Paddle[] paddles = { new(0), new(1) };
    private readonly Seat[] seats = { new(), new() };
    private readonly QuakeBot?[] bots = new QuakeBot?[2];
    private readonly List<Ball> balls = new();
    private readonly List<(float X, float Y, int Flash)> bumpers = new();
    private readonly int[] score = new int[2];
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, serveLeft = ServeTicks, serveTo;
    private int eventLeft, nextEvent = EventGap, quakeLeft, quakeOwner, overTicks, winner = -1;

    public RallyquakeGame(RallyquakeMode mode = RallyquakeMode.Solo, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        serveTo = this.random.Next(2);
        if (mode == RallyquakeMode.Solo) bots[1] = new QuakeBot(this.random);
    }

    public GameOverState State { get; private set; } = GameOverState.None;

    // Read-only views, for tests and tools.
    public RallyquakeMode Mode => mode;
    public int Ticks => tick;
    public int Score(int player) => score[player];
    public int Winner => winner;
    public Paddle PaddleOf(int player) => paddles[player];
    public IReadOnlyList<Ball> Balls => balls;
    public CourtEvent Event { get; private set; }
    public bool Quaking => quakeLeft > 0;
    /// <summary>Counts of things that happened, for tests: smash, dash, quake, ghost, nova, whiff, and each event.</summary>
    public readonly Dictionary<string, int> Counts = new();

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => ReadSeat(0, console, mirrored: false);

    // The top player faces the court from the far end, so their left is the screen's right.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode == RallyquakeMode.Versus) ReadSeat(1, console, mirrored: true);
        else if (!seats[1].LightsOff)
        {
            console.LightButtons(false, false, false, false);
            seats[1].LightsOff = true;
        }
    }

    private void ReadSeat(int id, IPlayerConsole console, bool mirrored)
    {
        var seat = seats[id];
        var p = paddles[id];
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        var move = stick.IsRight() ? 1 : stick.IsLeft() ? -1 : 0;
        seat.Move = mirrored ? -move : move;
        Latch(buttons.IsGreenPushed(), ref seat.GreenWas, ref seat.Pending.Smash);
        Latch(buttons.IsBluePushed(), ref seat.BlueWas, ref seat.Pending.Dash);
        Latch(buttons.IsRedPushed(), ref seat.RedWas, ref seat.Pending.Quake);
        Latch(buttons.IsYellowPushed(), ref seat.YellowWas, ref seat.Pending.Ghost);

        // Lit when usable. Written only when they change (each write is a slow I2C transfer), or every half second.
        var on = winner < 0;
        var lights = (Red: on && p.CanQuake, Green: on && p.WhiffTicks == 0, Blue: on && p.CanDash, Yellow: on && p.CanGhost);
        if (lights == seat.LightsShown && tick - seat.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: lights.Yellow);
        seat.LightsShown = lights;
        seat.LightsWrittenAt = tick;
    }

    private static void Latch(bool down, ref bool was, ref bool pending)
    {
        if (down && !was) pending = true;
        was = down;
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
        TickEffects();
        if (winner >= 0)
        {
            overTicks++;
            Dissolve();
            if (overTicks >= OverTicks && State == GameOverState.None)
                State = mode == RallyquakeMode.Solo ? GameOverState.EndOfGame
                    : winner == 0 ? GameOverState.Player1Wins : GameOverState.Player2Wins;
            return;
        }

        if (Event != CourtEvent.None)
        {
            if (--eventLeft <= 0) EndEvent();
        }
        else if (--nextEvent <= 0)
        {
            StartEvent();
            nextEvent = EventGap;
        }
        if (serveLeft > 0 && --serveLeft == 0) Serve();

        foreach (var p in paddles) TickPaddle(p);
        if (quakeLeft > 0 && --quakeLeft == 0)
            foreach (var b in balls)
                if (Math.Abs(b.Vy) < 0.35f) b.Vy = b.Vy < 0 ? -0.35f : 0.35f;
        foreach (var b in balls.ToList())
        {
            if (winner >= 0) break;   // A ball scored the winning point: the others don't play on.
            if (balls.Contains(b)) TickBall(b);
        }
    }

    private void TickPaddle(Paddle p)
    {
        var seat = seats[p.Id];
        QuakeInput input;
        if (bots[p.Id] is { } bot) input = bot.Decide(p, balls);
        else
        {
            input = seat.Pending;
            input.Move = seat.Move;
            seat.Pending = default;
        }

        p.Width = Event == CourtEvent.Shrink ? Court.ShrunkPaddle : Court.FullPaddle;
        var speed = p.WhiffTicks > 0 ? WhiffSpeed : bots[p.Id] != null ? BotSpeed : HumanSpeed;
        if (input.Move != 0) p.Dir = input.Move;
        var before = p.X;
        p.X = Clamp(p, p.X + input.Move * speed);
        if (input.Dash && p.CanDash)
        {
            var from = p.X;
            p.X = Clamp(p, p.X + p.Dir * DashDistance);
            p.DashCooldown = DashCooldownTicks;
            Dashed(p, from);
            Sfx.Play(Sfx.Dash, 0.8f);
            Count("dash");
        }
        p.Vx = p.X - before;
        if (input.Smash && p.ArmTicks == 0 && p.WhiffTicks == 0) p.ArmTicks = ArmWindow;
        if (input.Quake && p.CanQuake)
        {
            p.Meter -= Court.QuakeCost;
            quakeLeft = QuakeTicks;
            quakeOwner = p.Id;
            Quaked(p);
            Sfx.Play(RallyquakeSounds.Quake);
            Count("quake");
        }
        if (input.Ghost && p.CanGhost)
        {
            p.Meter -= Court.GhostCost;
            p.GhostLoaded = true;
            Say("GHOST", p, Purple);
            Sfx.Play(Sfx.Freeze, 0.8f);
            Count("ghost");
        }
        if (p.ArmTicks > 0 && --p.ArmTicks == 0)
        {
            p.WhiffTicks = WhiffTicks;
            Count("whiff");
            Sfx.Play(Sfx.Miss, 0.6f);
        }
        if (p.WhiffTicks > 0) p.WhiffTicks--;
        if (p.DashCooldown > 0) p.DashCooldown--;
    }

    private static float Clamp(Paddle p, float x) => Math.Clamp(x, p.Width / 2f, Court.Size - p.Width / 2f);

    private void Serve()
    {
        balls.Add(new Ball
        {
            X = 31, Y = 31, Vx = (float)(random.NextDouble() * 0.7 - 0.35), Vy = serveTo == 0 ? 0.55f : -0.55f,
        });
    }

    private void TickBall(Ball b)
    {
        // Forces, once a tick.
        b.Vx += b.Spin;
        b.Spin *= 0.985f;
        if (Event == CourtEvent.BlackHole)
        {
            float dx = 32 - (b.X + 1), dy = 32 - (b.Y + 1);
            var d2 = Math.Max(dx * dx + dy * dy, 16);
            var d = MathF.Sqrt(d2);
            b.Vx += dx / d * 9 / d2;
            b.Vy += dy / d * 9 / d2;
        }
        if (Event == CourtEvent.Wind)
        {
            if (b.Y is > 14 and < 24) b.Vx += 0.014f;
            if (b.Y is > 40 and < 50) b.Vx -= 0.014f;
        }
        if (quakeLeft > 0) b.Vy += quakeOwner == 1 ? 0.022f : -0.022f;
        var v = MathF.Sqrt(b.Vx * b.Vx + b.Vy * b.Vy);
        if (v > Court.SpeedCap)
        {
            b.Vx *= Court.SpeedCap / v;
            b.Vy *= Court.SpeedCap / v;
        }
        b.Trail.Insert(0, (b.X, b.Y));
        while (b.Trail.Count > Math.Min(3 + b.Heat, 10)) b.Trail.RemoveAt(b.Trail.Count - 1);

        // Movement, in steps of at most one pixel so nothing is skipped.
        var steps = Math.Max(1, (int)MathF.Ceiling(Math.Max(Math.Abs(b.Vx), Math.Abs(b.Vy))));
        for (var s = 0; s < steps; s++)
        {
            b.X += b.Vx / steps;
            b.Y += b.Vy / steps;
            if (b.X < 0)
            {
                b.X = -b.X;
                b.Vx = Math.Abs(b.Vx);
                b.Spin *= -0.5f;
                WallSpark(b, 0);
                Sfx.PlayVaried(Sfx.Wall, 0.6f);
            }
            else if (b.X > Court.Size - Court.BallSize)
            {
                b.X = 2 * (Court.Size - Court.BallSize) - b.X;
                b.Vx = -Math.Abs(b.Vx);
                b.Spin *= -0.5f;
                WallSpark(b, 63);
                Sfx.PlayVaried(Sfx.Wall, 0.6f);
            }
            BounceOffBumpers(b);
            foreach (var p in paddles)
            {
                var reached = p.Id == 0 ? b.Y >= p.ContactY && b.Y < p.ContactY + 2.5f : b.Y <= p.ContactY && b.Y > p.ContactY - 2.5f;
                if (p.Facing(b) && reached && Math.Abs(b.X + 1 - p.X) <= p.Width / 2f + 1)
                {
                    Return(b, p);
                    return;
                }
            }
            if (b.Y > Court.Size || b.Y < -Court.BallSize)
            {
                Goal(b, scorer: b.Y > Court.Size ? 1 : 0);
                return;
            }
        }
    }

    private void BounceOffBumpers(Ball b)
    {
        for (var i = 0; i < bumpers.Count; i++)
        {
            var (x, y, _) = bumpers[i];
            float dx = b.X + 1 - x, dy = b.Y + 1 - y;
            var d = MathF.Sqrt(dx * dx + dy * dy);
            if (d >= 4 || d < 0.01f) continue;
            float nx = dx / d, ny = dy / d;
            var dot = b.Vx * nx + b.Vy * ny;
            if (dot < 0)
            {
                b.Vx -= 2 * dot * nx;
                b.Vy -= 2 * dot * ny;
            }
            b.X = x + nx * 4 - 1;
            b.Y = y + ny * 4 - 1;
            if (Math.Abs(b.Vy) < 0.3f) b.Vy = b.Vy < 0 ? -0.3f : 0.3f;
            bumpers[i] = (x, y, 10);
            Sfx.PlayVaried(Sfx.Bumper, 0.8f);
            Sparks(b.X + 1, b.Y + 1, Yellow, 4, 0.6f);
        }
    }

    private void Return(Ball b, Paddle p)
    {
        var offset = Math.Clamp((b.X + 1 - p.X) / (p.Width / 2f), -1, 1);
        b.Heat++;
        var speed = Court.SpeedAt(b.Heat);
        var smash = p.ArmTicks > 0;
        if (smash)
        {
            speed *= 1.7f;
            p.ArmTicks = 0;
            Count("smash");
        }
        b.Y = p.ContactY;
        b.Vy = (p.Id == 0 ? -1 : 1) * speed;
        b.Vx = offset * 0.75f + p.Vx * 0.25f;
        b.Spin = p.Vx * 0.01f;
        b.Ghost = p.GhostLoaded ? p.Id : -1;
        p.GhostLoaded = false;
        p.Meter = Math.Min(Court.MaxMeter, p.Meter + 1);
        foreach (var bot in bots) bot?.Rethink(b.Heat);
        Hit(b, p, smash);
        if (smash) Sfx.Play(Sfx.HeavyShot);
        else Sfx.Play(Sfx.Paddle, pitch: 1 + Math.Min(b.Heat, 12) * 0.03f);

        if (b.Heat == Court.MaxHeat && balls.Count < 3)
        {
            Nova(b);
            Sfx.Play(Sfx.BigExplosion, 0.7f);
            Count("nova");
            balls.Add(b.Copy(-0.6f));
            balls.Add(b.Copy(0.6f));
        }
    }

    private void Goal(Ball b, int scorer)
    {
        balls.Remove(b);
        score[scorer]++;
        Scored(b, scorer);
        Sfx.Play(Sfx.Score);
        if (score[scorer] >= WinningScore)
        {
            winner = scorer;
            balls.Clear();
            EndEvent();
            quakeLeft = 0;
            return;
        }
        if (balls.Count == 0)
        {
            serveLeft = ServeTicks;
            serveTo = 1 - scorer;
        }
    }

    private void StartEvent()
    {
        Event = (CourtEvent)random.Next(1, 6);
        eventLeft = EventLength;
        Count(Event.ToString());
        if (Event == CourtEvent.Bumpers)
        {
            bumpers.Add((16, 24, 0));
            bumpers.Add((48, 24, 0));
            bumpers.Add((32, 40, 0));
        }
        if (Event == CourtEvent.Multiball && balls.Count > 0)
        {
            var b = balls[0];
            balls.Add(new Ball { X = b.X, Y = b.Y, Vx = -b.Vx, Vy = b.Vy, Heat = b.Heat });
        }
        Announce(Event);
        Sfx.Play(Sfx.Warning, 0.7f);
    }

    private void EndEvent()
    {
        Event = CourtEvent.None;
        bumpers.Clear();
    }

    private void Count(string what) => Counts[what] = Counts.GetValueOrDefault(what) + 1;

    /// <summary>One controller's latched input and the lights last written to it.</summary>
    private class Seat
    {
        public int Move;
        public QuakeInput Pending;
        public bool GreenWas, BlueWas, RedWas, YellowWas, LightsOff;
        public (bool Red, bool Green, bool Blue, bool Yellow) LightsShown;
        public int LightsWrittenAt = -100;
    }
}
