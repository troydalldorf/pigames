using System.Diagnostics;
using System.Drawing;
using Breakout.Bits;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Inputs;
using Core.Scores;

namespace Breakout;

public enum BreakoutMode
{
    Solo,
    Versus,
    Coop,
}

/// <summary>
/// Breakout for one player, or two players sharing one end: player 1's paddle on the front row,
/// player 2's on the back row (player 2 sits opposite and plays upside down). The ball belongs to
/// whoever touched it last. See the Breakout Redesign page for the rules.
///
/// The game runs in fixed 30-per-second steps timed by a clock, not one step per frame, so its
/// speed doesn't change when a frame takes longer (two players' controllers, busy effects).
/// </summary>
public class BreakoutGame : IDuoPlayableGameElement, IHighScoreGame, IClockTimed
{
    private const double StepMs = 1000.0 / 30;
    private const int PlayTop = 6;        // The dotted line under the score row.
    private const int MaxBalls = 8;
    private const float MaxSpeed = 1.9f;
    private const float MinAngle = 0.22f; // Radians from vertical: straight up can loop forever.
    private const float MaxAngle = 1.2f;  // About 69°: any flatter and the ball crawls sideways, or never comes down.
    private const float CapsuleChance = 0.15f;
    private const int StuckAfterSteps = 300; // 10 s without touching a brick: start shaking the ball loose.
    private const int ZapCharges = 3;
    private const int ZapChain = 5;       // Bricks one zap can hop through.
    private const float ZapHop = 18;      // Furthest a zap jumps from one brick to the next.
    private const int StormSteps = 240;   // 8 s of Storm.
    private const float StormReach = 12;  // Furthest a storm bolt strikes from the ball's centre.
    private const int StormEvery = 14;    // Steps between storm strikes, per ball.

    private static readonly Color P1Color = Color.FromArgb(40, 215, 255);
    private static readonly Color P2Color = Color.FromArgb(255, 79, 166);
    private static readonly Color HudColor = Color.FromArgb(42, 42, 51);
    private static readonly Color SteelColor = Color.FromArgb(90, 95, 110);
    private static readonly Color SteelEdge = Color.FromArgb(139, 145, 163);
    private static readonly Color ToughColor = Color.FromArgb(217, 217, 230);
    private static readonly Color CrackedColor = Color.FromArgb(138, 138, 153);
    private static readonly Color GemColor = Color.FromArgb(180, 107, 255);
    private static readonly Color ExplosiveA = Color.FromArgb(255, 138, 31);
    private static readonly Color ExplosiveB = Color.FromArgb(255, 59, 48);
    private static readonly Color FireA = Color.FromArgb(255, 138, 31);
    private static readonly Color FireB = Color.FromArgb(255, 210, 31);
    private static readonly Color[] RowColors =
    {
        Color.FromArgb(255, 59, 48), Color.FromArgb(255, 138, 31), Color.FromArgb(255, 196, 0),
        Color.FromArgb(47, 224, 106), Color.FromArgb(61, 123, 255), Color.FromArgb(155, 92, 255),
        Color.FromArgb(40, 224, 224),
    };

    private readonly BreakoutMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random = new();
    private readonly Paddle[] players = { new(0, P1Color), new(1, P2Color) };
    private readonly List<Brick> bricks = new();
    private readonly List<Ball> balls = new();
    private readonly List<Capsule> capsules = new();
    private readonly List<(float X, float Y, int Owner)> bolts = new();
    private readonly Particles particles = new();
    private readonly FloatingText popups = new();
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly Banner banner = new();
    private readonly List<Lightning> zaps = new();

    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int level;
    private int sharedLives;
    private int clearAtStep = -1;
    private int lastProgressStep;
    private string? endMessage;
    private int endedAtStep;
    private GameOverState state = GameOverState.None;

    /// <param name="clockMs">Milliseconds clock; tests pass a fake one. Defaults to real time.</param>
    public BreakoutGame(BreakoutMode mode = BreakoutMode.Solo, Func<double>? clockMs = null)
    {
        this.mode = mode;
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;

        var twoPlayer = mode != BreakoutMode.Solo;
        players[0].Active = true;
        players[1].Active = twoPlayer;
        players[0].Y = twoPlayer ? 56 : 60;
        players[1].Y = 60;
        players[0].X = twoPlayer ? 20 : 27;
        players[1].X = 34;
        players[0].Lives = players[1].Lives = 3;
        sharedLives = mode == BreakoutMode.Coop ? 5 : 3;
        LoadLevel(0);
    }

    public GameOverState State => state;

    public string HighScoreKey => mode switch
    {
        BreakoutMode.Versus => "breakout-versus",
        BreakoutMode.Coop => "breakout-coop",
        _ => "breakout-1p",
    };

    public string HighScoreTitle => mode switch
    {
        BreakoutMode.Versus => "BREAKOUT VS",
        BreakoutMode.Coop => "BREAKOUT CO-OP",
        _ => "BREAKOUT 1P",
    };

    public int FinalScore => mode == BreakoutMode.Versus
        ? Math.Max(players[0].Score, players[1].Score)
        : players[0].Score;

    // Read-only views, for tests and tools.
    public IReadOnlyList<Ball> Balls => balls;
    public IReadOnlyList<Paddle> Players => players;
    public IReadOnlyList<Brick> Bricks => bricks;
    public int Level => level;
    public int Steps => step;
    public IReadOnlyList<Lightning> Zaps => zaps;

    /// <summary>Gives a player a power-up as if they caught its capsule: for tests and tools.</summary>
    public void GivePowerUp(int player, PowerUpKind kind) => ApplyPowerUp(players[player], kind);

    /// <summary>Presses a player's Green button for the next step: for tests and tools.</summary>
    public void PressGreen(int player) => players[player].PendingPress = true;

    public void HandleInput(IPlayerConsole player1Console) => ReadInput(players[0], player1Console);

    public void Handle2PInput(IPlayerConsole player2Console)
    {
        if (mode == BreakoutMode.Solo) return;
        // Player 2 sits opposite, so their left is the screen's right.
        ReadInput(players[1], new PlayerConsoleInversionDecorator(player2Console));
    }

    private void ReadInput(Paddle p, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        p.Direction = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        var green = console.ReadButtons().IsGreenPushed();
        if (green && !p.GreenDown) p.PendingPress = true;
        p.GreenDown = green;

        // Button lights: Green when there's something to launch, release or fire; Red when a ball is lost.
        var canAct = p.InPlay && (balls.Any(b => b.StuckTo == p.Id) || (p.Laser > 0 && p.LaserCooldown <= 0) || p.Zaps > 0);
        console.LightButtons(
            red: p.RedFlash > 0 && p.RedFlash / 3 % 2 == 0,
            green: canAct && step % 16 < 11,
            blue: false,
            yellow: false);
    }

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - StepMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var steps = (int)Math.Round(accumulatedMs / StepMs);
        accumulatedMs -= steps * StepMs;
        for (var i = 0; i < Math.Min(steps, 3); i++) Step();
    }

    private void Step()
    {
        step++;
        if (endMessage != null)
        {
            particles.Update();
            if (step - endedAtStep > 90 && state == GameOverState.None) state = EndState();
            return;
        }
        banner.Update();
        if (hitStop.Consume()) return;

        foreach (var p in players) MovePaddle(p);
        foreach (var b in bricks.ToArray())
        {
            if (b.HitFlash > 0) b.HitFlash--;
            if (b.BoomIn > 0 && --b.BoomIn == 0) Destroy(b, null, b.BoomOwner);
        }
        MoveBolts();
        foreach (var ball in balls.ToArray()) MoveBall(ball);
        foreach (var ball in balls.ToArray()) StormBall(ball);
        HandleLostBalls();
        MoveCapsules();

        foreach (var z in zaps) z.Update();
        zaps.RemoveAll(z => !z.Active);
        particles.Update();
        popups.Update();
        shake.Update();
        flash.Update();

        if (clearAtStep >= 0 && step >= clearAtStep)
        {
            clearAtStep = -1;
            LevelCleared();
        }
        var someoneOut = mode == BreakoutMode.Versus ? players.Any(p => p.Active && p.Lives <= 0) : sharedLives <= 0;
        if (someoneOut) End();
    }

    private void MovePaddle(Paddle p)
    {
        if (!p.InPlay) return;
        p.HoldSteps = p.Direction != 0 && p.Direction == p.HoldDirection ? p.HoldSteps + 1 : 0;
        p.HoldDirection = p.Direction;
        // Speed builds while the stick is held: taps are precise, a long push crosses the screen.
        var speed = Math.Min(2.6f, 1 + p.HoldSteps * 0.25f);
        p.X = Math.Clamp(p.X + p.Direction * speed, 0, 64 - p.Width);

        if (p.PendingPress)
        {
            p.PendingPress = false;
            p.LastPressStep = step;
            var launching = balls.Where(b => b.StuckTo == p.Id).ToList();
            foreach (var ball in launching) Launch(ball, p);
            // A press that launches a ball doesn't also spend a zap.
            if (launching.Count == 0 && p.Zaps > 0) Zap(p);
            if (p.Laser > 0 && p.LaserCooldown <= 0)
            {
                bolts.Add((p.X, p.Y - 1, p.Id));
                bolts.Add((p.X + p.Width - 1, p.Y - 1, p.Id));
                p.LaserCooldown = 8;
            }
        }

        if (p.Wide > 0) p.Wide--;
        if (p.Shrink > 0) p.Shrink--;
        if (p.Laser > 0) p.Laser--;
        if (p.Catch > 0) p.Catch--;
        if (p.Squash > 0) p.Squash--;
        if (p.LaserCooldown > 0) p.LaserCooldown--;
        if (p.RedFlash > 0) p.RedFlash--;
    }

    /// <summary>
    /// Chain lightning from the paddle: it jumps to the nearest brick, then hops brick to brick
    /// (nearest first, up to <see cref="ZapChain"/>), hitting each once. Steel stops nothing but
    /// is never a target. With no brick in reach it cracks up to the top and fizzles.
    /// </summary>
    private void Zap(Paddle p)
    {
        p.Zaps--;
        var from = new PointF(p.X + p.Width / 2f, p.Y - 1);
        var path = new List<PointF> { from };
        var hit = new List<Brick>();
        var here = from;
        while (hit.Count < ZapChain)
        {
            var next = bricks
                .Where(b => b.Breakable && !hit.Contains(b))
                .Select(b => (Brick: b, D: Distance(here, Centre(b))))
                .Where(t => hit.Count == 0 || t.D <= ZapHop)
                .OrderBy(t => t.D)
                .FirstOrDefault();
            if (next.Brick == null) break;
            hit.Add(next.Brick);
            here = Centre(next.Brick);
            path.Add(here);
        }
        if (hit.Count == 0) path.Add(new PointF(from.X + random.Next(-6, 7), PlayTop + 1));

        zaps.Add(new Lightning(path) { Forks = 2 + hit.Count / 2 });
        flash.Start(2, Color.FromArgb(14, 20, 48));
        shake.Start(4);
        hitStop.Trigger(2);
        p.Squash = 4;
        foreach (var b in hit)
        {
            particles.Burst(b.X, b.Y, Brick.Width, Brick.Height, Color.FromArgb(150, 180, 255), 6);
            HitBrick(b, null, p.Id);
        }
        if (hit.Count >= 3) popups.Add("ZAP X" + hit.Count, here.X, here.Y - 6, Capsule.ColorOf(PowerUpKind.Zap));
    }

    /// <summary>
    /// While Storm lasts, lightning crackles out from the ball. Every <see cref="StormEvery"/> steps
    /// the nearest breakable brick in reach takes a hit, and a bolt holds on it for a moment.
    /// </summary>
    private void StormBall(Ball ball)
    {
        if (ball.Storm <= 0)
        {
            ball.Crackle = null;
            return;
        }
        ball.Storm--;
        var centre = new PointF(ball.X + Ball.Size / 2f, ball.Y + Ball.Size / 2f);
        ball.Crackle ??= new RadialLightning(centre.X, centre.Y, 9, 5) { Forks = 1, Clip = new Rectangle(0, PlayTop + 1, 64, 64 - PlayTop - 1) };
        var crackle = ball.Crackle;
        crackle.X = centre.X;
        crackle.Y = centre.Y;

        if (ball.StormHold > 0)
        {
            if (--ball.StormHold > 0) crackle.Touch(ball.StormTarget.X, ball.StormTarget.Y);
            else crackle.Release();
        }
        else if (ball.StormCooldown > 0) ball.StormCooldown--;
        else if (ball.StuckTo == null)
        {
            var target = bricks
                .Where(b => b.Breakable)
                .Select(b => (Brick: b, D: Distance(centre, Centre(b))))
                .Where(t => t.D <= StormReach)
                .OrderBy(t => t.D)
                .FirstOrDefault();
            if (target.Brick is { } brick)
            {
                var at = Centre(brick);
                ball.StormTarget = (at.X, at.Y);
                ball.StormHold = 4;
                ball.StormCooldown = StormEvery;
                crackle.Touch(at.X, at.Y);
                particles.Burst(brick.X, brick.Y, Brick.Width, Brick.Height, Color.FromArgb(120, 160, 255), 5);
                shake.Start(2);
                HitBrick(brick, null, ball.Owner);
            }
        }
        crackle.Update();
        if (ball.Storm == 0) ball.Crackle = null;
    }

    private static PointF Centre(Brick b) => new(b.X + Brick.Width / 2f, b.Y + Brick.Height / 2f);

    private static float Distance(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private void Launch(Ball ball, Paddle p)
    {
        ball.StuckTo = null;
        // Aim by where the ball sits on the paddle.
        var angle = (ball.StuckOffset + 1 - p.Width / 2f) / (p.Width / 2f) * 0.9f;
        angle = ClampAngle(angle);
        ball.Dx = MathF.Sin(angle) * ball.Speed;
        ball.Dy = -MathF.Cos(angle) * ball.Speed;
    }

    private void MoveBolts()
    {
        for (var i = bolts.Count - 1; i >= 0; i--)
        {
            var (x, y, owner) = bolts[i];
            y -= 2;
            var hit = bricks.FirstOrDefault(b => x >= b.X && x < b.X + Brick.Width && y >= b.Y && y < b.Y + Brick.Height);
            if (hit != null) HitBrick(hit, null, owner);
            if (hit != null || y < PlayTop) bolts.RemoveAt(i);
            else bolts[i] = (x, y, owner);
        }
    }

    private void MoveBall(Ball ball)
    {
        if (ball.StuckTo is { } holder)
        {
            var p = players[holder];
            ball.X = p.X + Math.Min(ball.StuckOffset, p.Width - Ball.Size);
            ball.Y = p.Y - Ball.Size;
            return;
        }

        ball.Trail.Push(ball.X, ball.Y);
        if (ball.Fire > 0) ball.Fire--;
        // Move in small sub-steps, x then y, so the ball can't skip through a brick and corners bounce right.
        var n = (int)MathF.Ceiling(ball.Speed / 0.7f);
        for (var s = 0; s < n && !ball.Lost && ball.StuckTo == null; s++)
        {
            ball.X += ball.Dx / n;
            if (ball.X < 0) { ball.X = 0; ball.Dx = MathF.Abs(ball.Dx); }
            if (ball.X > 64 - Ball.Size) { ball.X = 64 - Ball.Size; ball.Dx = -MathF.Abs(ball.Dx); }
            var brick = bricks.FirstOrDefault(b => b.Overlaps(ball.X, ball.Y, Ball.Size));
            if (brick != null)
            {
                if (ball.Fire > 0 && brick.Breakable) Destroy(brick, ball, ball.Owner);
                else { ball.X -= ball.Dx / n; ball.Dx = -ball.Dx; HitBrick(brick, ball, ball.Owner); }
            }

            ball.Y += ball.Dy / n;
            if (ball.Y < PlayTop) { ball.Y = PlayTop; ball.Dy = MathF.Abs(ball.Dy); }
            brick = bricks.FirstOrDefault(b => b.Overlaps(ball.X, ball.Y, Ball.Size));
            if (brick != null)
            {
                if (ball.Fire > 0 && brick.Breakable) Destroy(brick, ball, ball.Owner);
                else { ball.Y -= ball.Dy / n; ball.Dy = -ball.Dy; HitBrick(brick, ball, ball.Owner); }
            }

            if (ball.Dy > 0) CheckPaddles(ball);
        }
        if (ball.Y > 64) ball.Lost = true;
    }

    private void CheckPaddles(Ball ball)
    {
        // Front row first: player 1 can block (and steal) a ball heading for player 2.
        foreach (var p in players.Where(p => p.InPlay).OrderBy(p => p.Y))
        {
            var bottom = ball.Y + Ball.Size;
            if (bottom < p.Y || bottom > p.Y + 2.5f || ball.X + Ball.Size <= p.X || ball.X >= p.X + p.Width) continue;

            var rel = Math.Clamp((ball.X + 1 - (p.X + p.Width / 2f)) / (p.Width / 2f), -1, 1);
            ball.Owner = p.Id;
            ball.Combo = 0;
            p.Squash = 4;
            ball.Speed = Math.Min(MaxSpeed, ball.Speed + 0.035f);
            var speed = ball.Speed;
            // A little randomness on every hit; much more if the ball has found a loop that misses every brick.
            var jitter = Looping ? 0.35 : 0.06;
            var angle = rel * 1.05f + (float)(random.NextDouble() * 2 * jitter - jitter);

            // Smash: Green pressed just before the ball landed.
            if (step - p.LastPressStep <= 4)
            {
                speed *= 1.4f;
                angle *= 1.2f;
                ball.Smash = true;
                particles.Burst(ball.X, ball.Y, 2, 2, Color.White, 8);
                popups.Add("SMASH", ball.X, p.Y - 9, p.Color);
            }
            angle = ClampAngle(angle);
            ball.Dx = MathF.Sin(angle) * speed;
            ball.Dy = -MathF.Cos(angle) * speed;
            ball.Y = p.Y - Ball.Size;

            if (p.Catch > 0)
            {
                ball.StuckTo = p.Id;
                ball.StuckOffset = ball.X - p.X;
            }
            return;
        }
    }

    private bool Looping => step - lastProgressStep > StuckAfterSteps;

    /// <summary>Turns a ball's direction by a random amount, keeping its speed and some vertical motion.</summary>
    private void Nudge(Ball ball)
    {
        var angle = MathF.Atan2(ball.Dx, -ball.Dy) + (float)(random.NextDouble() * 0.6 - 0.3);
        var speed = MathF.Sqrt(ball.Dx * ball.Dx + ball.Dy * ball.Dy);
        var dx = MathF.Sin(angle) * speed;
        var dy = -MathF.Cos(angle) * speed;
        if (MathF.Abs(dy) < speed * MathF.Cos(MaxAngle)) return; // Too flat: it would crawl sideways.
        ball.Dx = dx;
        ball.Dy = dy;
    }

    /// <summary>Keeps an angle (radians from straight up) between MinAngle and MaxAngle either side.</summary>
    private float ClampAngle(float angle)
    {
        var sign = angle < 0 ? -1 : angle > 0 ? 1 : (random.Next(2) == 0 ? -1 : 1);
        return sign * Math.Clamp(MathF.Abs(angle), MinAngle, MaxAngle);
    }

    private void HitBrick(Brick brick, Ball? ball, int owner)
    {
        if (!brick.Breakable)
        {
            if (Looping && ball != null) Nudge(ball);
            brick.HitFlash = 3;
            particles.Burst(brick.X, brick.Y, Brick.Width, Brick.Height, Color.FromArgb(154, 160, 176), 3);
            return;
        }
        lastProgressStep = step;
        brick.Hp--;
        brick.HitFlash = 3;
        if (brick.Hp > 0)
        {
            brick.Color = CrackedColor;
            particles.Burst(brick.X, brick.Y, Brick.Width, Brick.Height, ToughColor, 4);
            Award(owner, 5);
            return;
        }
        Destroy(brick, ball, owner);
    }

    private void Destroy(Brick brick, Ball? ball, int owner)
    {
        if (!bricks.Remove(brick)) return;
        lastProgressStep = step;

        var points = brick.Points;
        if (ball != null)
        {
            ball.Combo = Math.Min(5, ball.Combo + 1);
            points *= ball.Combo;
            if (ball.Smash)
            {
                points *= 2;
                ball.Smash = false;
            }
            if (ball.Combo >= 2) popups.Add("X" + ball.Combo, brick.X + 3, brick.Y - 6, players[owner].Color);
        }
        Award(owner, points);
        particles.Shatter(brick.X, brick.Y, Brick.Width, Brick.Height, brick.Color, ball?.Dx ?? 0);

        if (brick.Type == BrickType.Gem || random.NextDouble() < CapsuleChance)
        {
            var kinds = Enum.GetValues<PowerUpKind>();
            // Gems never drop Shrink.
            var kind = brick.Type == BrickType.Gem ? kinds[random.Next(kinds.Length - 1)] : kinds[random.Next(kinds.Length)];
            capsules.Add(new Capsule(brick.X + 1, brick.Y, kind));
        }

        if (brick.Type == BrickType.Explosive)
        {
            shake.Start(7);
            hitStop.Trigger(3);
            particles.Burst(brick.X - 2, brick.Y - 2, Brick.Width + 4, Brick.Height + 4, FireB, 22);
            foreach (var near in bricks.Where(b => b.Breakable && Math.Abs(b.X - brick.X) <= 7 && Math.Abs(b.Y - brick.Y) <= 4))
            {
                if (near.BoomIn == 0) near.BoomIn = 4;
                near.BoomOwner = owner;
            }
        }

        if (!bricks.Any(b => b.Breakable) && clearAtStep < 0)
        {
            // Last brick: freeze, burst, flash.
            hitStop.Trigger(12);
            flash.Start(4, Color.FromArgb(43, 43, 51));
            shake.Start(6);
            particles.Burst(brick.X, brick.Y, Brick.Width, Brick.Height, Color.White, 50);
            clearAtStep = step + 40;
        }
    }

    private void HandleLostBalls()
    {
        foreach (var ball in balls.Where(b => b.Lost).ToList())
        {
            balls.Remove(ball);
            var p = players[ball.Owner];
            shake.Start(5);
            p.RedFlash = 20;
            if (mode == BreakoutMode.Versus)
            {
                if (balls.Any(b => b.Owner == p.Id)) continue;
                p.Lives--;
                if (p.Lives > 0) Serve(p);
            }
            else if (balls.Count == 0)
            {
                sharedLives--;
                if (sharedLives > 0) Serve(mode == BreakoutMode.Coop && p.InPlay ? p : players[0]);
            }
        }
    }

    private void MoveCapsules()
    {
        foreach (var c in capsules)
        {
            c.Y += 0.45f;
            foreach (var p in players.Where(p => p.InPlay))
            {
                if (c.Y + Capsule.Height < p.Y || c.Y > p.Y + Paddle.Height || c.X + Capsule.Width <= p.X || c.X >= p.X + p.Width) continue;
                c.Gone = true;
                ApplyPowerUp(p, c.Kind);
                break;
            }
            if (c.Y > 64) c.Gone = true;
        }
        capsules.RemoveAll(c => c.Gone);
    }

    private void ApplyPowerUp(Paddle p, PowerUpKind kind)
    {
        popups.Add(Capsule.NameOf(kind), p.X + p.Width / 2f, p.Y - 8, Capsule.ColorOf(kind));
        switch (kind)
        {
            case PowerUpKind.Wide: p.Wide = 300; p.Shrink = 0; break;
            case PowerUpKind.Shrink: p.Shrink = 240; p.Wide = 0; break;
            case PowerUpKind.Laser: p.Laser = 300; break;
            case PowerUpKind.Catch: p.Catch = 300; break;
            case PowerUpKind.Zap: p.Zaps = ZapCharges; break;
            case PowerUpKind.Storm:
                var charged = balls.Where(b => b.Owner == p.Id).ToList();
                if (charged.Count == 0) charged = balls.Take(1).ToList();
                foreach (var b in charged) b.Storm = StormSteps;
                flash.Start(2, Color.FromArgb(10, 16, 48));
                break;
            case PowerUpKind.Fire:
                foreach (var b in balls.Where(b => b.Owner == p.Id)) b.Fire = 150;
                break;
            case PowerUpKind.Multi:
                var mine = balls.Where(b => b.Owner == p.Id && b.StuckTo == null).ToList();
                if (mine.Count == 0) mine = balls.Where(b => b.StuckTo == null).Take(1).ToList();
                foreach (var b in mine)
                foreach (var turn in new[] { -0.5f, 0.5f })
                {
                    if (balls.Count >= MaxBalls) break;
                    // Angle from straight up, as if the ball were rising, turned and kept in range.
                    var angle = ClampAngle(MathF.Atan2(b.Dx, -MathF.Abs(b.Dy)) + turn);
                    balls.Add(b.CloneWithDirection(angle));
                }
                break;
        }
    }

    private void Award(int owner, int points)
    {
        if (mode == BreakoutMode.Versus) players[owner].Score += points;
        else players[0].Score += points;
    }

    private void LoadLevel(int index)
    {
        level = index;
        bricks.Clear();
        balls.Clear();
        capsules.Clear();
        bolts.Clear();
        zaps.Clear();
        var layout = Levels.Layouts[index % Levels.Layouts.Length];
        for (var row = 0; row < layout.Length; row++)
        for (var col = 0; col < layout[row].Length && col < 9; col++)
        {
            if (Levels.TypeOf(layout[row][col]) is not { } type) continue;
            var color = type switch
            {
                BrickType.Steel => SteelColor,
                BrickType.Tough => ToughColor,
                BrickType.Gem => GemColor,
                BrickType.Explosive => ExplosiveA,
                _ => RowColors[row % RowColors.Length],
            };
            bricks.Add(new Brick(1 + col * 7, 8 + row * 4, type, color));
        }
        foreach (var p in players.Where(p => p.InPlay)) Serve(p);
        banner.Show($"LEVEL {index + 1}");
        lastProgressStep = step;
    }

    private void Serve(Paddle p)
    {
        var speed = Math.Min(MaxSpeed, 1.05f + level * 0.08f);
        balls.Add(new Ball
        {
            X = p.X + p.Width / 2f - 1, Y = p.Y - Ball.Size, Owner = p.Id, StuckTo = p.Id,
            StuckOffset = p.Width / 2f - 1, Speed = speed,
        });
    }

    private void LevelCleared()
    {
        if (mode == BreakoutMode.Versus)
        {
            foreach (var p in players.Where(p => p.InPlay)) p.Score += 100 + 50 * p.Lives;
        }
        else players[0].Score += 100 + 50 * sharedLives;

        if (level + 1 >= Levels.Layouts.Length) End();
        else LoadLevel(level + 1);
    }

    private void End()
    {
        if (endMessage != null) return;
        endedAtStep = step;
        if (mode == BreakoutMode.Versus)
        {
            var (a, b) = (players[0].Score, players[1].Score);
            endMessage = a == b ? "DRAW" : a > b ? "P1 WINS" : "P2 WINS";
        }
        else endMessage = bricks.Any(b => b.Breakable) ? "GAME OVER" : "YOU WIN";
    }

    private GameOverState EndState()
    {
        if (mode != BreakoutMode.Versus) return GameOverState.EndOfGame;
        var (a, b) = (players[0].Score, players[1].Score);
        return a == b ? GameOverState.Draw : a > b ? GameOverState.Player1Wins : GameOverState.Player2Wins;
    }

    public void Draw(IDisplay display)
    {
        var d = new OffsetDisplay(display);
        shake.Apply(d);
        flash.Draw(d);
        DrawHud(d);

        foreach (var b in bricks)
        {
            var color = b.Type == BrickType.Explosive ? ColorFx.Pulse(ExplosiveA, ExplosiveB, step) : b.Color;
            if (b.HitFlash > 0 || b.BoomIn > 0) color = Color.White;
            Fill(d, b.X, b.Y, Brick.Width, Brick.Height, color);
            if (b.Type == BrickType.Steel) Fill(d, b.X, b.Y, Brick.Width, 1, SteelEdge);
            if (b.Type == BrickType.Gem && ColorFx.Twinkle(step, b.X)) d.SetPixel(b.X + 1 + step / 8 % 4, b.Y + 1, Color.White);
            if (b.Type == BrickType.Tough && b.Hp == 1)
            {
                d.SetPixel(b.X + 2, b.Y + 1, Color.FromArgb(58, 58, 68));
                d.SetPixel(b.X + 3, b.Y + 2, Color.FromArgb(58, 58, 68));
            }
        }

        foreach (var c in capsules)
        {
            var x = (int)c.X;
            var y = (int)c.Y;
            Fill(d, x, y, Capsule.Width, Capsule.Height, c.Color);
            if (step % 10 < 5) d.SetPixel(x + 1 + step / 4 % 2, y + 1, Color.White);
        }

        foreach (var (x, y, _) in bolts) Fill(d, (int)x, (int)y, 1, 2, Color.FromArgb(255, 107, 91));
        foreach (var z in zaps) z.Draw(d);
        if (endMessage == null)
            foreach (var ball in balls) ball.Crackle?.Draw(d);
        particles.Draw(d);

        foreach (var p in players.Where(p => p.InPlay))
        {
            var squash = p.Squash > 0;
            Fill(d, (int)p.X, p.Y - (squash ? 1 : 0), p.Width, Paddle.Height + (squash ? 1 : 0), squash ? Color.White : p.Color);
            if (p.Laser > 0)
            {
                d.SetPixel((int)p.X, p.Y - 1, ExplosiveB);
                d.SetPixel((int)p.X + p.Width - 1, p.Y - 1, ExplosiveB);
            }
            if (p.Catch > 0 && step % 8 < 4) Fill(d, (int)p.X + 1, p.Y, p.Width - 2, 1, Color.FromArgb(255, 196, 0));
            // Charged: a spark skips along the top of the paddle, one dot per zap left above it.
            if (p.Zaps > 0)
            {
                if (step % 3 != 0) d.SetPixel((int)p.X + (step * 7 + p.Id * 3) % p.Width, p.Y, Color.White);
                for (var i = 0; i < p.Zaps; i++) d.SetPixel((int)p.X + p.Width / 2 - p.Zaps + 1 + i * 2 - 1, p.Y - 2, Capsule.ColorOf(PowerUpKind.Zap));
            }
        }

        foreach (var ball in balls)
        {
            var color = ball.Fire > 0 ? ColorFx.Pulse(FireA, FireB, step, 2)
                : ball.Storm > 0 ? Color.FromArgb(205, 225, 255)
                : players[ball.Owner].Color;
            if (ball.StuckTo == null) ball.Trail.Draw(d, color, Ball.Size);
            Fill(d, (int)MathF.Round(ball.X), (int)MathF.Round(ball.Y), Ball.Size, Ball.Size, ball.Smash ? Color.White : color);
        }

        popups.Draw(d);
        banner.Draw(d);

        if (endMessage != null)
        {
            Fill(d, 0, 27, 64, 11, Color.Black);
            var color = endMessage.StartsWith("P1") ? P1Color : endMessage.StartsWith("P2") ? P2Color : Color.White;
            TinyFont.DrawCentered(d, 32, 30, step % 20 < 14 ? color : ColorFx.Dim(color, 0.5f), endMessage);
        }
    }

    private void DrawHud(IDisplay d)
    {
        for (var x = 0; x < 64; x += 2) d.SetPixel(x, PlayTop, HudColor);
        var s1 = players[0].Score.ToString();
        TinyFont.Draw(d, 0, 0, mode == BreakoutMode.Versus ? P1Color : Color.White, s1);
        if (mode == BreakoutMode.Versus)
        {
            var s2 = players[1].Score.ToString();
            TinyFont.Draw(d, 64 - TinyFont.Width(s2), 0, P2Color, s2);
            for (var i = 0; i < players[0].Lives; i++) d.SetPixel(TinyFont.Width(s1) + 2 + i * 2, 4, P1Color);
            for (var i = 0; i < players[1].Lives; i++) d.SetPixel(64 - TinyFont.Width(s2) - 3 - i * 2, 4, P2Color);
        }
        else
        {
            for (var i = 0; i < sharedLives; i++) Fill(d, 62 - i * 3, 1, 2, 2, ExplosiveB);
            TinyFont.Draw(d, 30, 0, HudColor, "L" + (level + 1));
        }
    }

    private static void Fill(IDisplay d, int x, int y, int width, int height, Color color) =>
        d.DrawRectangle(x, y, width, height, color, color);
}
