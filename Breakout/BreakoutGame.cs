using System.Diagnostics;
using System.Drawing;
using Breakout.Bits;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace Breakout;

public enum BreakoutMode
{
    Solo,
    Versus,
    Coop,
}

/// <summary>
/// Breakout for one player, or two players sharing one end, one paddle on the front row and one
/// on the back (player 2 sits opposite and plays upside down). The front paddle gets first touch of every
/// ball, so the players swap rows every 10 seconds of play. The ball belongs to whoever touched it last.
/// See the Breakout Redesign page for the rules.
///
/// 32 levels in four worlds (see <see cref="Levels"/>), then Endless. World 1 is the original eight
/// levels, unchanged. Later worlds add sliders, regrowth, shields, portals and bosses, and more
/// power-ups join the drops. Once a player has reached a later world, a picker offers it at the start.
///
/// The game runs in fixed 30-per-second steps timed by a clock, not one step per frame, so its
/// speed doesn't change when a frame takes longer (two players' controllers, busy effects).
/// </summary>
public class BreakoutGame : IDuoPlayableGameElement, IHighScoreGame, IClockTimed
{
    private const double StepMs = 1000.0 / 30;
    private const int PlayTop = 6;        // The dotted line under the score row.
    private const int MaxBalls = 8;
    private const float MinAngle = 0.22f; // Radians from vertical: straight up can loop forever.
    private const float MaxAngle = 1.2f;  // About 69°: any flatter and the ball crawls sideways, or never comes down.
    private const float CapsuleChance = 0.15f;
    private const int StuckAfterSteps = 300; // 10 s without touching a brick: start shaking the ball loose.
    private const int RegrowSteps = 180;
    private const int MaxLives = 6;
    private const int BossBonus = 500;
    private const int AllClearBonus = 5000;
    private const int FrontRowY = 56;
    private const int BackRowY = 60;
    private const int RowTurnSteps = 300;    // 10 s in front, counted only while a ball is in flight.
    private const int RowWarningSteps = 45;  // The paddles blink for the last 1.5 s of a turn.
    private const int RowSlideSteps = 4;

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
    private static readonly Color RegrowColor = Color.FromArgb(47, 224, 106);
    private static readonly Color RegrowDark = Color.FromArgb(10, 77, 34);
    private static readonly Color ShieldColor = Color.FromArgb(20, 120, 130);
    private static readonly Color ShieldEdge = Color.FromArgb(120, 255, 255);
    private static readonly Color SliderColor = Color.FromArgb(255, 170, 60);
    private static readonly Color IceColor = Color.FromArgb(170, 225, 255);
    private static readonly Color[] PortalColors = { Color.FromArgb(255, 79, 166), Color.FromArgb(40, 224, 224) };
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
    private readonly List<(Brick Brick, int At)> dormant = new();
    private readonly List<Ball> balls = new();
    private readonly List<Capsule> capsules = new();
    private readonly List<(float X, float Y, int Owner)> bolts = new();
    private readonly List<(float X, float Y)> embers = new();
    private readonly List<(string Text, float X, float Y, Color Color)> hints = new();
    private readonly Particles particles = new();
    private readonly FloatingText popups = new();
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly Banner banner = new();

    private LevelDef def = Levels.Get(0);
    private Boss? boss;
    private string? nextBanner;
    private int hintsAtStep;
    private readonly MusicLoop music = new();
    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int level;
    private int sharedLives;
    private int clearAtStep = -1;
    private int lastProgressStep;
    private int rowTurn;      // Steps since the rows last swapped.
    private int rowSlide;     // Steps left of the swap animation.
    private bool rowsExplained;
    private string? endMessage;
    private int endedAtStep;
    private GameOverState state = GameOverState.None;

    // World picker, shown at the start once a later world has been reached.
    private bool picking;
    private int pickWorld;
    private int unlockedWorld;
    private int lastPickDirection;

    /// <param name="clockMs">Milliseconds clock; tests pass a fake one. Defaults to real time.</param>
    /// <param name="startLevel">Start here and skip the world picker (tests and tools).</param>
    public BreakoutGame(BreakoutMode mode = BreakoutMode.Solo, Func<double>? clockMs = null, int? startLevel = null)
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
        // Who starts in front is a coin toss, so neither seat always gets the first turn there.
        var firstInFront = random.Next(2);
        players[0].Y = twoPlayer && firstInFront == 0 ? FrontRowY : BackRowY;
        players[1].Y = twoPlayer && firstInFront == 1 ? FrontRowY : BackRowY;
        players[0].X = twoPlayer ? 20 : 27;
        players[1].X = 34;
        players[0].Lives = players[1].Lives = 3;
        sharedLives = mode == BreakoutMode.Coop ? 5 : 3;

        unlockedWorld = WorldStore.Load(HighScoreKey);
        if (startLevel is { } start) LoadLevel(start);
        else if (unlockedWorld > 0)
        {
            picking = true;
            pickWorld = unlockedWorld;
            ShowPreview();
        }
        else LoadLevel(0);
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
    public Boss? CurrentBoss => boss;
    public int Level => level;
    public int Steps => step;
    public bool Picking => picking;
    public int BossesBeaten { get; private set; }

    private int World => Levels.WorldOf(level);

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

        // Button lights: Green when there's something to launch, release or fire (or a world to pick); Red when a ball is lost.
        var canAct = picking ? p.Id == 0 : p.InPlay && (balls.Any(b => b.StuckTo == p.Id) || (p.Laser > 0 && p.LaserCooldown <= 0));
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
        PlayMusic();
    }

    /// <summary>Each world has its key (heard in the picker too), and the last few bricks speed it up; bosses have their own tune.</summary>
    private void PlayMusic()
    {
        if (endMessage != null) return;
        if (boss != null && !picking) music.Play(BreakoutMusic.Boss, boss.PhaseTwo || boss.Hp * 3 <= boss.MaxHp ? 1 : 0);
        else
        {
            var world = Levels.IsEndless(level) ? (level - Levels.Defined) / Levels.PerWorld : World;
            var few = !picking && bricks.Count(b => b.Breakable) <= 8;
            music.Play(BreakoutMusic.Worlds[world % BreakoutMusic.Worlds.Length], few ? 1 : 0, picking ? 0.4f : 0.6f);
        }
    }

    private void Step()
    {
        step++;
        if (picking)
        {
            Pick();
            return;
        }
        if (endMessage != null)
        {
            particles.Update();
            if (step - endedAtStep > 90 && state == GameOverState.None) state = EndState();
            return;
        }
        banner.Update();
        if (!banner.Active && nextBanner != null)
        {
            banner.Show(nextBanner);
            nextBanner = null;
        }
        if (hints.Count > 0 && step >= hintsAtStep)
        {
            foreach (var (text, x, y, color) in hints) popups.Add(text, x, y, color, 50);
            hints.Clear();
        }
        if (hitStop.Consume()) return;

        foreach (var p in players) MovePaddle(p);
        TakeTurnsInFront();
        MoveSliders();
        Regrow();
        foreach (var b in bricks.ToArray())
        {
            if (b.HitFlash > 0) b.HitFlash--;
            if (b.BoomIn > 0 && --b.BoomIn == 0) Destroy(b, null, b.BoomOwner);
        }
        MoveBoss();
        MoveBolts();
        foreach (var ball in balls.ToArray()) MoveBall(ball);
        HandleLostBalls();
        MoveCapsules();
        MoveEmbers();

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

    private void Pick()
    {
        var p = players[0];
        if (p.Direction != 0 && lastPickDirection == 0)
        {
            var next = Math.Clamp(pickWorld + p.Direction, 0, unlockedWorld);
            if (next != pickWorld)
            {
                pickWorld = next;
                Sfx.Play(Sfx.Tick);
                ShowPreview();
            }
        }
        lastPickDirection = p.Direction;
        players[1].PendingPress = false;
        if (!p.PendingPress) return;
        p.PendingPress = false;
        picking = false;
        Sfx.Play(Sfx.Select);
        LoadLevel(pickWorld * Levels.PerWorld);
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
            foreach (var ball in balls.Where(b => b.StuckTo == p.Id)) Launch(ball, p);
            if (p.Laser > 0 && p.LaserCooldown <= 0)
            {
                bolts.Add((p.X, p.Y - 1, p.Id));
                bolts.Add((p.X + p.Width - 1, p.Y - 1, p.Id));
                p.LaserCooldown = 8;
                Sfx.PlayVaried(Sfx.Laser, 0.7f);
            }
        }

        if (p.Wide > 0) p.Wide--;
        if (p.Shrink > 0) p.Shrink--;
        if (p.Laser > 0) p.Laser--;
        if (p.Catch > 0) p.Catch--;
        if (p.Slow > 0) p.Slow--;
        if (p.Magnet > 0) p.Magnet--;
        if (p.Twin > 0) p.Twin--;
        if (p.Squash > 0) p.Squash--;
        if (p.LaserCooldown > 0) p.LaserCooldown--;
        if (p.RedFlash > 0) p.RedFlash--;
    }

    /// <summary>
    /// Two players: swap the front and back rows when a turn is up. The swap waits for a moment when no ball
    /// is about to land, so it never takes a ball away from a paddle that was lined up for it.
    /// </summary>
    private void TakeTurnsInFront()
    {
        if (mode == BreakoutMode.Solo) return;
        if (rowSlide > 0) rowSlide--;
        if (balls.All(b => b.StuckTo != null)) return;
        rowTurn++;
        if (RowsAboutToSwap && !rowsExplained)
        {
            rowsExplained = true;
            popups.Add("SWITCH", 32, 46, Color.White, RowWarningSteps);
        }
        if (rowTurn < RowTurnSteps || balls.Any(b => b.StuckTo == null && b.Dy > 0 && b.Y > 40)) return;
        rowTurn = 0;
        rowSlide = RowSlideSteps;
        (players[0].Y, players[1].Y) = (players[1].Y, players[0].Y);
        Sfx.Play(Sfx.Swish, 0.7f);
    }

    private bool RowsAboutToSwap => mode != BreakoutMode.Solo && rowTurn >= RowTurnSteps - RowWarningSteps;

    /// <summary>Where to draw a paddle: its row, or on the way there just after a swap.</summary>
    private int DrawnY(Paddle p) => p.Y + (p.Y == FrontRowY ? 1 : -1) * rowSlide * (BackRowY - FrontRowY) / RowSlideSteps;

    private void Launch(Ball ball, Paddle p)
    {
        ball.StuckTo = null;
        // Aim by where the ball sits on the paddle.
        var angle = (ball.StuckOffset + 1 - p.Width / 2f) / (p.Width / 2f) * 0.9f;
        angle = ClampAngle(angle);
        ball.Dx = MathF.Sin(angle) * ball.Speed;
        ball.Dy = -MathF.Cos(angle) * ball.Speed;
        Sfx.Play(Sfx.Click, 0.8f, 1.3f);
    }

    /// <summary>Slider rows swing about 3 pixels either way, every 6 seconds, alternate rows in opposite directions.</summary>
    private void MoveSliders()
    {
        var swing = MathF.Sin(step * 0.035f) * 3;
        foreach (var b in bricks)
        {
            if (b.Type != BrickType.Slider) continue;
            var x = Math.Clamp(b.BaseX + (int)MathF.Round(swing * b.SlideDirection), 0, 64 - Brick.Width);
            if (x == b.X) continue;
            var moved = x - b.X;
            b.X = x;
            // Push any ball it slid into out of the way, sending it off in the slider's direction.
            foreach (var ball in balls.Where(ball => ball.StuckTo == null && b.Overlaps(ball.X, ball.Y, ball.Size)))
            {
                ball.X = Math.Clamp(moved > 0 ? b.X + Brick.Width : b.X - ball.Size, 0, 64 - ball.Size);
                ball.Dx = moved > 0 ? MathF.Abs(ball.Dx) : -MathF.Abs(ball.Dx);
            }
        }
    }

    /// <summary>Broken regrowth bricks come back while any other breakable brick stands; never on top of a ball.</summary>
    private void Regrow()
    {
        if (dormant.Count == 0) return;
        if (!bricks.Any(b => b.Breakable && b.Type != BrickType.Regrow))
        {
            dormant.Clear();
            return;
        }
        for (var i = dormant.Count - 1; i >= 0; i--)
        {
            var (brick, at) = dormant[i];
            if (step < at) continue;
            if (balls.Any(b => brick.Overlaps(b.X, b.Y, b.Size)))
            {
                dormant[i] = (brick, step + 10);
                continue;
            }
            dormant.RemoveAt(i);
            brick.Hp = 1;
            brick.HitFlash = 4;
            brick.BoomIn = 0;
            bricks.Add(brick);
            particles.Burst(brick.X, brick.Y, Brick.Width, Brick.Height, RegrowColor, 5);
            Sfx.Play(Sfx.Pop, 0.35f, 0.8f);
        }
    }

    private void MoveBoss()
    {
        if (boss == null) return;
        foreach (var x in boss.Update()) embers.Add((x, boss.Y + boss.H));
        // If the boss moved into a ball, push the ball out underneath.
        foreach (var ball in balls.Where(b => b.StuckTo == null && boss.Overlaps(b.X, b.Y, b.Size)))
        {
            ball.Y = boss.Y + boss.H;
            ball.Dy = MathF.Abs(ball.Dy);
        }
    }

    private void MoveEmbers()
    {
        var speed = boss?.PhaseTwo == true ? 0.7f : 0.55f;
        for (var i = embers.Count - 1; i >= 0; i--)
        {
            var (x, y) = embers[i];
            y += speed;
            var hit = players.FirstOrDefault(p => p.InPlay && y + 2 >= p.Y && y <= p.Y + Paddle.Height && x >= p.X && x < p.X + p.Width);
            if (hit != null)
            {
                // An ember shrinks the paddle it lands on for 4 seconds.
                hit.Shrink = 120;
                hit.Wide = 0;
                hit.RedFlash = 12;
                Sfx.Play(Sfx.PowerDown, 0.8f);
                particles.Burst(x - 1, hit.Y - 1, 3, 2, FireA, 8);
                embers.RemoveAt(i);
            }
            else if (y > 62) embers.RemoveAt(i);
            else embers[i] = (x, y);
        }
    }

    private void MoveBolts()
    {
        for (var i = bolts.Count - 1; i >= 0; i--)
        {
            var (x, y, owner) = bolts[i];
            y -= 2;
            var hit = bricks.FirstOrDefault(b => x >= b.X && x < b.X + Brick.Width && y >= b.Y && y < b.Y + Brick.Height);
            if (hit != null) HitBrick(hit, null, owner, fromBelow: true);
            // Bosses shrug lasers off: the ball does the damage.
            var blocked = boss != null && (boss.Overlaps(x, y, 1) || boss.SatelliteAt(x, y, 1) != null);
            if (blocked) particles.Burst(x, y, 1, 1, SteelEdge, 2);
            if (hit != null || blocked || y < PlayTop) bolts.RemoveAt(i);
            else bolts[i] = (x, y, owner);
        }
    }

    private void MoveBall(Ball ball)
    {
        if (ball.StuckTo is { } holder)
        {
            var p = players[holder];
            ball.X = p.X + Math.Min(ball.StuckOffset, p.Width - ball.Size);
            ball.Y = p.Y - ball.Size;
            return;
        }

        ball.Trail.Push(ball.X, ball.Y);
        if (ball.Fire > 0) ball.Fire--;
        if (ball.PortalCool > 0) ball.PortalCool--;
        Magnetise(ball);
        var scale = Slowed(ball) ? 0.67f : 1f;
        // Move in small sub-steps, x then y, so the ball can't skip through a brick and corners bounce right.
        var n = Math.Max(1, (int)MathF.Ceiling(ball.Speed * scale / 0.7f));
        for (var s = 0; s < n && !ball.Lost && ball.StuckTo == null; s++)
        {
            var dx = ball.Dx * scale / n;
            ball.X += dx;
            if (ball.X < 0) { ball.X = 0; ball.Dx = MathF.Abs(ball.Dx); Sfx.PlayVaried(Sfx.Wall, 0.5f); }
            if (ball.X > 64 - ball.Size) { ball.X = 64 - ball.Size; ball.Dx = -MathF.Abs(ball.Dx); Sfx.PlayVaried(Sfx.Wall, 0.5f); }
            Collide(ball, dx, 0);

            var dy = ball.Dy * scale / n;
            ball.Y += dy;
            if (ball.Y < PlayTop) { ball.Y = PlayTop; ball.Dy = MathF.Abs(ball.Dy); Sfx.PlayVaried(Sfx.Wall, 0.5f); }
            Collide(ball, 0, dy);

            if (ball.Dy > 0) CheckPaddles(ball);
            if (ball.Dy > 0 && ball.Y + ball.Size > 63) CatchInNet(ball);
            UsePortals(ball);
        }
        if (ball.Y > 64) ball.Lost = true;
    }

    /// <summary>After moving the ball by (dx, dy), bounce it off whatever it now overlaps.</summary>
    private void Collide(Ball ball, float dx, float dy)
    {
        var brick = bricks.FirstOrDefault(b => b.Overlaps(ball.X, ball.Y, ball.Size));
        if (brick != null)
        {
            var fromBelow = dy < 0;
            if (ball.Fire > 0 && CanBreak(brick, fromBelow)) Destroy(brick, ball, ball.Owner);
            else
            {
                Bounce(ball, dx, dy);
                HitBrick(brick, ball, ball.Owner, fromBelow);
            }
            return;
        }
        if (boss == null) return;
        if (boss.Overlaps(ball.X, ball.Y, ball.Size))
        {
            Bounce(ball, dx, dy);
            DamageBoss(ball.Owner, ball.Mega ? 3 : ball.Fire > 0 ? 2 : 1, ball);
        }
        else if (boss.SatelliteAt(ball.X, ball.Y, ball.Size) is { } sat)
        {
            Bounce(ball, dx, dy);
            boss.Break(sat);
            lastProgressStep = step;
            Award(ball.Owner, 5);
            Sfx.PlayVaried(Sfx.Hit, 0.5f);
            particles.Burst(sat.X, sat.Y, Boss.SatelliteSize, Boss.SatelliteSize, ShieldEdge, 6);
        }
    }

    private static void Bounce(Ball ball, float dx, float dy)
    {
        ball.X -= dx;
        ball.Y -= dy;
        if (dx != 0) ball.Dx = -ball.Dx;
        if (dy != 0) ball.Dy = -ball.Dy;
    }

    private void CheckPaddles(Ball ball)
    {
        // Front row first: that player can block (and steal) a ball heading for the one behind. A TWIN paddle counts as its owner's.
        var surfaces = players.Where(p => p.InPlay)
            .SelectMany(p => p.Twin > 0 ? new[] { (P: p, X: p.X, Twin: false), (P: p, X: p.TwinX, Twin: true) } : new[] { (P: p, X: p.X, Twin: false) })
            .OrderBy(t => t.P.Y);
        foreach (var (p, px, twin) in surfaces)
        {
            var bottom = ball.Y + ball.Size;
            if (bottom < p.Y || bottom > p.Y + 2.5f || ball.X + ball.Size <= px || ball.X >= px + p.Width) continue;

            var rel = Math.Clamp((ball.X + ball.Size / 2f - (px + p.Width / 2f)) / (p.Width / 2f), -1, 1);
            ball.Owner = p.Id;
            ball.Combo = 0;
            p.Squash = 4;
            Sfx.PlayVaried(Sfx.Paddle, 0.8f);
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
                Sfx.Play(Sfx.Hit, 0.8f);
                particles.Burst(ball.X, ball.Y, 2, 2, Color.White, 8);
                popups.Add("SMASH", ball.X, p.Y - 9, p.Color);
            }
            // Still looping: half the time, aim at a brick that's left, from below so a shield can break.
            if (Looping && random.Next(2) == 0 && AimAtBrick(ball, p.Y - ball.Size) is { } aim) angle = aim;
            angle = ClampAngle(angle);
            ball.Dx = MathF.Sin(angle) * speed;
            ball.Dy = -MathF.Cos(angle) * speed;
            ball.Y = p.Y - ball.Size;

            if (p.Catch > 0 && !twin)
            {
                ball.StuckTo = p.Id;
                ball.StuckOffset = ball.X - p.X;
            }
            return;
        }
    }

    /// <summary>NET: the ball got past every paddle; bounce it back if someone has a charge.</summary>
    private void CatchInNet(Ball ball)
    {
        var holder = mode == BreakoutMode.Versus
            ? (players[ball.Owner].Net > 0 ? players[ball.Owner] : null)
            : players.FirstOrDefault(p => p.InPlay && p.Net > 0);
        if (holder == null) return;
        holder.Net--;
        ball.Y = 63 - ball.Size - 0.01f;
        ball.Dy = -MathF.Abs(ball.Dy);
        ball.Combo = 0;
        Sfx.Play(Sfx.Bounce, 0.9f, 0.8f);
        particles.Burst(ball.X - 2, 62, 6, 1, Capsule.ColorOf(PowerUpKind.Net), 8);
    }

    private bool Slowed(Ball ball) => mode == BreakoutMode.Versus ? players[ball.Owner].Slow > 0 : players.Any(p => p.InPlay && p.Slow > 0);

    /// <summary>MAGNET: a falling ball in the lower half curves gently toward the paddle, keeping its speed.</summary>
    private void Magnetise(Ball ball)
    {
        if (ball.Dy <= 0 || ball.Y < 32) return;
        var holder = mode == BreakoutMode.Versus
            ? (players[ball.Owner].Magnet > 0 ? players[ball.Owner] : null)
            : players.Where(p => p.InPlay && p.Magnet > 0).OrderBy(p => MathF.Abs(p.X + p.Width / 2f - ball.X)).FirstOrDefault();
        if (holder == null) return;
        var diff = holder.X + holder.Width / 2f - (ball.X + ball.Size / 2f);
        if (MathF.Abs(diff) < 1) return;
        var speed = MathF.Sqrt(ball.Dx * ball.Dx + ball.Dy * ball.Dy);
        var limit = speed * MathF.Sin(MaxAngle);
        var dx = Math.Clamp(ball.Dx + MathF.Sign(diff) * 0.04f, -limit, limit);
        ball.Dx = dx;
        ball.Dy = MathF.Sqrt(speed * speed - dx * dx);
    }

    private void UsePortals(Ball ball)
    {
        // Portals are one way, and take only rising balls: in at the first of each pair (pink, low),
        // out at the second (cyan, high). A ball can't come round to the way in again without falling
        // below it and bouncing off a paddle, so it can never loop through them forever.
        var portals = def.PortalList;
        if (ball.PortalCool > 0 || portals.Length == 0 || ball.Dy >= 0) return;
        var cx = ball.X + ball.Size / 2f;
        var cy = ball.Y + ball.Size / 2f;
        for (var i = 0; i < portals.Length; i += 2)
        {
            var (px, py) = portals[i];
            if (cx < px || cx >= px + 4 || cy < py || cy >= py + 4) continue;
            var (ox, oy) = portals[i ^ 1];
            ball.X = ox + 2 - ball.Size / 2f;
            ball.Y = oy + 2 - ball.Size / 2f;
            ball.PortalCool = 20;
            ball.Trail.Clear();
            Sfx.Play(Sfx.Swish, 0.7f);
            particles.Burst(ox, oy, 4, 4, PortalColors[(i ^ 1) % 2], 8);
            return;
        }
    }

    private bool Looping => step - lastProgressStep > StuckAfterSteps;

    /// <summary>An angle from straight up that sends the ball at the underside of a random breakable brick, or a boss.</summary>
    private float? AimAtBrick(Ball ball, float fromY)
    {
        var targets = bricks.Where(b => b.Breakable).Select(b => (X: b.X + Brick.Width / 2f, Y: b.Y + Brick.Height)).ToList();
        if (boss != null) targets.Add((boss.X + boss.W / 2f, boss.Y + boss.H));
        if (targets.Count == 0) return null;
        var (tx, ty) = targets[random.Next(targets.Count)];
        tx += (float)(random.NextDouble() * 4 - 2);
        var bx = ball.X + ball.Size / 2f;
        var angle = MathF.Atan2(tx - bx, fromY - ty);
        if (MathF.Abs(angle) > MaxAngle) return null;
        // Only if steel isn't in the way.
        for (var t = 0.05f; t < 0.95f; t += 0.05f)
        {
            var x = bx + (tx - bx) * t;
            var y = fromY + (ty - fromY) * t;
            if (bricks.Any(b => b.Type == BrickType.Steel && b.Overlaps(x - 1, y - 1, 2))) return null;
        }
        return angle;
    }

    private float MaxSpeed => World >= 3 ? 2.15f : 1.9f;

    /// <summary>Serve speed: World 1 as it always was (1.05 + 0.08 a level); each later world starts a little lower and climbs again.</summary>
    public static float ServeSpeed(int level)
    {
        if (Levels.IsEndless(level)) return Math.Min(2.15f, 1.59f + (level - Levels.Defined) % Levels.PerWorld * 0.07f);
        var world = level / Levels.PerWorld;
        return Math.Min(2.15f, 1.05f + world * 0.18f + level % Levels.PerWorld * 0.08f);
    }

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

    private static bool CanBreak(Brick brick, bool fromBelow) =>
        brick.Breakable && (brick.Type != BrickType.Shield || fromBelow);

    private void HitBrick(Brick brick, Ball? ball, int owner, bool fromBelow)
    {
        if (!CanBreak(brick, fromBelow))
        {
            if (Looping && ball != null) Nudge(ball);
            brick.HitFlash = 3;
            Sfx.PlayVaried(Sfx.Clang, 0.4f);
            particles.Burst(brick.X, brick.Y, Brick.Width, Brick.Height, brick.Type == BrickType.Shield ? ShieldEdge : Color.FromArgb(154, 160, 176), 3);
            return;
        }
        if (brick.Type != BrickType.Regrow) lastProgressStep = step; // Regrowth can be broken forever: not progress.
        if (ball?.Mega == true)
        {
            Destroy(brick, ball, owner);
            return;
        }
        brick.Hp--;
        brick.HitFlash = 3;
        if (brick.Hp > 0)
        {
            brick.Color = CrackedColor;
            Sfx.PlayVaried(Sfx.Hit, 0.6f);
            particles.Burst(brick.X, brick.Y, Brick.Width, Brick.Height, ToughColor, 4);
            Award(owner, 5);
            return;
        }
        Destroy(brick, ball, owner);
    }

    private void Destroy(Brick brick, Ball? ball, int owner)
    {
        if (!bricks.Remove(brick)) return;
        if (brick.Type != BrickType.Regrow) lastProgressStep = step;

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
        // Higher rows ring higher; a combo climbs further.
        var row = Math.Clamp((brick.Y - 8) / 4, 0, 11);
        Sfx.Play(Sfx.Break, 0.8f, 1.35f - row * 0.06f + (ball?.Combo ?? 0) * 0.08f);
        if (ball is { Combo: >= 2 }) Sfx.Play(Sfx.Combo, 0.6f, 0.9f + ball.Combo * 0.1f);
        Award(owner, points);
        particles.Shatter(brick.X, brick.Y, Brick.Width, Brick.Height, brick.Color, ball?.Dx ?? 0);

        if (brick.Type == BrickType.Regrow)
        {
            // Comes back later; it never drops a capsule, so it can't be farmed.
            brick.Color = brick.BaseColor;
            dormant.Add((brick, step + RegrowSteps));
        }
        else if (brick.Type == BrickType.Gem || random.NextDouble() < CapsuleChance)
        {
            capsules.Add(new Capsule(brick.X + 1, brick.Y, PickPowerUp(brick.Type == BrickType.Gem)));
        }

        if (brick.Type == BrickType.Explosive)
        {
            shake.Start(7);
            Sfx.Play(Sfx.SmallExplosion);
            hitStop.Trigger(3);
            particles.Burst(brick.X - 2, brick.Y - 2, Brick.Width + 4, Brick.Height + 4, FireB, 22);
            foreach (var near in bricks.Where(b => b.Breakable && Math.Abs(b.X - brick.X) <= 7 && Math.Abs(b.Y - brick.Y) <= 4))
            {
                if (near.BoomIn == 0) near.BoomIn = 4;
                near.BoomOwner = owner;
            }
        }

        if (def.Boss == BossKind.None && !bricks.Any(b => b.Breakable)) StartClear(brick.X, brick.Y, Brick.Width, Brick.Height);
    }

    /// <summary>
    /// What a capsule holds. World 1 drops only the original six (gems never Shrink). NET and SLOW join
    /// from World 2, MAGNET and TWIN from World 3, where a gem is sometimes a 1UP.
    /// </summary>
    private PowerUpKind PickPowerUp(bool gem)
    {
        var world = World;
        if (gem && world >= 2 && random.Next(6) == 0) return PowerUpKind.ExtraLife;
        var pool = new List<PowerUpKind> { PowerUpKind.Wide, PowerUpKind.Multi, PowerUpKind.Laser, PowerUpKind.Catch, PowerUpKind.Fire };
        if (!gem) pool.Add(PowerUpKind.Shrink);
        if (world >= 1) pool.AddRange(new[] { PowerUpKind.Net, PowerUpKind.Slow });
        if (world >= 2) pool.AddRange(new[] { PowerUpKind.Magnet, PowerUpKind.Twin });
        return pool[random.Next(pool.Count)];
    }

    private void DamageBoss(int owner, int damage, Ball ball)
    {
        if (boss == null) return;
        if (boss.Guard > 0)
        {
            Sfx.PlayVaried(Sfx.Clang, 0.3f);
            return;
        }
        boss.Guard = 15;
        var wasPhaseTwo = boss.PhaseTwo;
        var before = boss.Hp;
        boss.Hp = Math.Max(0, boss.Hp - damage);
        boss.Flash = 3;
        lastProgressStep = step;
        Award(owner, 10 * damage);
        Sfx.PlayVaried(Sfx.Hit, 0.75f);
        shake.Start(2);
        particles.Burst(ball.X, ball.Y, ball.Size, ball.Size, FireB, 6);

        if (boss.Hp <= 0)
        {
            DefeatBoss(owner);
            return;
        }
        // Every third of its health gone, it drops a capsule: often a MEGA ball.
        var third = Math.Max(1, boss.MaxHp / 3);
        if (before / third != boss.Hp / third)
        {
            var kind = random.NextDouble() < 0.4 ? PowerUpKind.Mega : PickPowerUp(false);
            capsules.Add(new Capsule(boss.X + boss.W / 2f - 2, boss.Y + boss.H, kind));
        }
        if (!wasPhaseTwo && boss.PhaseTwo)
        {
            popups.Add("PHASE 2", 32, boss.Y + boss.H + 4, ExplosiveB, 40);
            Sfx.Play(Sfx.Hurt);
            shake.Start(8);
            flash.Start(3, Color.FromArgb(60, 10, 8));
        }
    }

    private void DefeatBoss(int owner)
    {
        var b = boss!;
        boss = null;
        BossesBeaten++;
        embers.Clear();
        Award(owner, BossBonus);
        popups.Add("+" + BossBonus, b.X + b.W / 2f, b.Y - 2, mode == BreakoutMode.Versus ? players[owner].Color : Color.White, 50);
        Sfx.Play(Sfx.BigExplosion);
        hitStop.Trigger(10);
        shake.Start(12);
        particles.Burst(b.X, b.Y, b.W, b.H, FireA, 40);
        particles.Burst(b.X, b.Y, b.W, b.H, FireB, 30);
        StartClear(b.X, b.Y, b.W, b.H);
    }

    private void StartClear(float x, float y, int width, int height)
    {
        if (clearAtStep >= 0) return;
        // Freeze, burst, flash.
        hitStop.Trigger(12);
        Sfx.Play(Sfx.Clear);
        flash.Start(4, Color.FromArgb(43, 43, 51));
        shake.Start(6);
        particles.Burst(x, y, width, height, Color.White, 50);
        clearAtStep = step + 40;
    }

    private void HandleLostBalls()
    {
        foreach (var ball in balls.Where(b => b.Lost).ToList())
        {
            balls.Remove(ball);
            var p = players[ball.Owner];
            shake.Start(5);
            p.RedFlash = 20;
            Sfx.Play(Sfx.Drain);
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
        Sfx.Play(kind switch { PowerUpKind.Shrink => Sfx.PowerDown, PowerUpKind.ExtraLife => Sfx.ExtraLife, _ => Sfx.PowerUp });
        popups.Add(Capsule.NameOf(kind), p.X + p.Width / 2f, p.Y - 8, Capsule.ColorOf(kind));
        switch (kind)
        {
            case PowerUpKind.Wide: p.Wide = 300; p.Shrink = 0; break;
            case PowerUpKind.Shrink: p.Shrink = 240; p.Wide = 0; break;
            case PowerUpKind.Laser: p.Laser = 300; break;
            case PowerUpKind.Catch: p.Catch = 300; break;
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
            case PowerUpKind.Net: p.Net = Math.Min(3, p.Net + 1); break;
            case PowerUpKind.Slow: p.Slow = 240; break;
            case PowerUpKind.Magnet: p.Magnet = 300; break;
            case PowerUpKind.Twin: p.Twin = 300; break;
            case PowerUpKind.ExtraLife:
                if (mode == BreakoutMode.Versus) p.Lives = Math.Min(MaxLives, p.Lives + 1);
                else sharedLives = Math.Min(MaxLives, sharedLives + 1);
                break;
            case PowerUpKind.Mega:
                var megas = balls.Where(b => b.Owner == p.Id).ToList();
                if (megas.Count == 0) megas = balls.ToList();
                foreach (var b in megas)
                {
                    b.Mega = true;
                    b.X = Math.Min(b.X, 64 - b.Size);
                }
                break;
        }
    }

    private void Award(int owner, int points)
    {
        if (mode == BreakoutMode.Versus) players[owner].Score += points;
        else players[0].Score += points;
    }

    /// <summary>Builds a level's bricks (and boss), without serving: the picker uses it to show a world's first level.</summary>
    private void BuildLevel(int index)
    {
        level = index;
        def = Levels.Get(index);
        bricks.Clear();
        dormant.Clear();
        balls.Clear();
        capsules.Clear();
        bolts.Clear();
        embers.Clear();
        hints.Clear();
        var rows = def.Rows;
        for (var row = 0; row < rows.Length; row++)
        for (var col = 0; col < rows[row].Length && col < 9; col++)
        {
            if (Levels.TypeOf(rows[row][col]) is not { } type) continue;
            var color = type switch
            {
                BrickType.Steel => SteelColor,
                BrickType.Tough => ToughColor,
                BrickType.Gem => GemColor,
                BrickType.Explosive => ExplosiveA,
                BrickType.Regrow => RegrowColor,
                BrickType.Shield => ShieldColor,
                BrickType.Slider => SliderColor,
                _ => RowColors[row % RowColors.Length],
            };
            bricks.Add(new Brick(1 + col * 7, 8 + row * 4, type, color) { SlideDirection = row % 2 == 0 ? 1 : -1 });
        }
        boss = def.Boss == BossKind.None ? null : new Boss(def.Boss, def.BossHp, random);
    }

    private void ShowPreview() => BuildLevel(pickWorld * Levels.PerWorld);

    private void LoadLevel(int index)
    {
        BuildLevel(index);
        foreach (var p in players.Where(p => p.InPlay)) Serve(p);

        var world = World;
        if (!Levels.IsEndless(index) && world > unlockedWorld)
        {
            unlockedWorld = world;
            WorldStore.Save(HighScoreKey, world);
        }

        // Banners: a new world gets its name first; a boss gets its name.
        if (index == Levels.Defined) { banner.Show("ENDLESS"); nextBanner = $"LEVEL {index + 1}"; }
        else if (index % Levels.PerWorld == 0 && world > 0 && !Levels.IsEndless(index)) { banner.Show($"WORLD {world + 1}"); nextBanner = Levels.Worlds[world].Name; }
        else if (boss != null) { banner.Show("BOSS"); nextBanner = boss.Name; }
        else { banner.Show($"LEVEL {index + 1}"); nextBanner = null; }

        // The first level with something new labels it, once the banners are done.
        hintsAtStep = step + (nextBanner != null ? 80 : 40);
        if (index == Levels.FirstUse('m')) Hint(BrickType.Slider, "SLIDERS", SliderColor);
        if (index == Levels.FirstUse('r')) Hint(BrickType.Regrow, "REGROW", RegrowColor);
        if (index == Levels.FirstUse('h')) Hint(BrickType.Shield, "SHIELDS", ShieldEdge);
        if (index == Levels.FirstUse('p'))
        {
            var (px, py) = def.PortalList[0];
            hints.Add(("PORTAL", Math.Clamp(px + 2, 14, 50), py - 6, PortalColors[0]));
        }
        lastProgressStep = step;
    }

    private void Hint(BrickType type, string text, Color color)
    {
        var first = bricks.FirstOrDefault(b => b.Type == type);
        if (first != null) hints.Add((text, Math.Clamp(first.X + 3, 14, 50), first.Y - 6, color));
    }

    private void Serve(Paddle p)
    {
        var speed = ServeSpeed(level);
        balls.Add(new Ball
        {
            X = p.X + p.Width / 2f - 1, Y = p.Y - 2, Owner = p.Id, StuckTo = p.Id,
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

        if (level + 1 == Levels.Defined)
        {
            // All 32 cleared: a big bonus, then Endless.
            if (mode == BreakoutMode.Versus) foreach (var p in players.Where(p => p.InPlay)) p.Score += AllClearBonus;
            else players[0].Score += AllClearBonus;
            Sfx.Play(Sfx.Bonus);
        }
        else Sfx.Play(Sfx.LevelUp);
        LoadLevel(level + 1);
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
        else endMessage = "GAME OVER";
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
        Backdrop.Draw(d, Levels.IsEndless(level) ? (level - Levels.Defined) / Levels.PerWorld % 4 : World, step);
        if (picking)
        {
            DrawPicker(d);
            return;
        }
        DrawHud(d);
        DrawPortals(d);

        foreach (var (b, at) in dormant)
        {
            // A faint outline blinks for the last second before a regrowth brick returns.
            if (at - step < 30 && step % 6 < 3) d.DrawRectangle(b.X, b.Y, Brick.Width, Brick.Height, RegrowDark);
        }
        foreach (var b in bricks) DrawBrick(d, b, 1);

        if (boss != null) DrawBoss(d, boss);
        foreach (var (x, y) in embers) Fill(d, (int)x, (int)y, 1, 2, step % 6 < 3 ? FireA : FireB);

        foreach (var c in capsules)
        {
            var x = (int)c.X;
            var y = (int)c.Y;
            var color = c.Kind is PowerUpKind.ExtraLife or PowerUpKind.Mega && step % 8 < 4 ? Color.White : c.Color;
            if (c.Kind == PowerUpKind.Mega && step % 8 < 4) color = FireB;
            Fill(d, x, y, Capsule.Width, Capsule.Height, color);
            if (step % 10 < 5) d.SetPixel(x + 1 + step / 4 % 2, y + 1, Color.White);
        }

        foreach (var (x, y, _) in bolts) Fill(d, (int)x, (int)y, 1, 2, Color.FromArgb(255, 107, 91));
        particles.Draw(d);
        DrawNets(d);

        foreach (var p in players.Where(p => p.InPlay))
        {
            var y = DrawnY(p);
            // Both paddles blink when they're about to swap rows.
            var color = RowsAboutToSwap && step % 8 < 4 ? ColorFx.Dim(p.Color, 0.35f) : p.Color;
            var squash = p.Squash > 0;
            if (p.Twin > 0 && (p.Twin > 60 || step % 6 < 4))
            {
                var tx = (int)p.TwinX;
                d.DrawRectangle(tx, y, p.Width, Paddle.Height, ColorFx.Dim(p.Color, 0.6f), ColorFx.Dim(p.Color, 0.2f));
            }
            Fill(d, (int)p.X, y - (squash ? 1 : 0), p.Width, Paddle.Height + (squash ? 1 : 0), squash ? Color.White : color);
            if (p.Laser > 0)
            {
                d.SetPixel((int)p.X, y - 1, ExplosiveB);
                d.SetPixel((int)p.X + p.Width - 1, y - 1, ExplosiveB);
            }
            if (p.Catch > 0 && step % 8 < 4) Fill(d, (int)p.X + 1, y, p.Width - 2, 1, Color.FromArgb(255, 196, 0));
            if (p.Magnet > 0 && step % 10 < 5)
            {
                var m = Capsule.ColorOf(PowerUpKind.Magnet);
                d.SetPixel((int)p.X + p.Width / 2 - 1, y + 1, m);
                d.SetPixel((int)p.X + p.Width / 2, y + 1, m);
            }
        }

        foreach (var ball in balls)
        {
            var color = ball.Fire > 0 ? ColorFx.Pulse(FireA, FireB, step, 2) : players[ball.Owner].Color;
            if (Slowed(ball) && ball.Fire == 0) color = ColorFx.Pulse(color, IceColor, step, 8);
            if (ball.StuckTo == null) ball.Trail.Draw(d, color, ball.Size);
            var bx = (int)MathF.Round(ball.X);
            var by = (int)MathF.Round(ball.Y) + (ball.StuckTo is { } on ? DrawnY(players[on]) - players[on].Y : 0);
            Fill(d, bx, by, ball.Size, ball.Size, ball.Smash || ball.Mega ? Color.White : color);
            if (ball.Mega) d.SetPixel(bx + 1, by + 1, color);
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

    private void DrawBrick(IDisplay d, Brick b, float dim)
    {
        var color = b.Type == BrickType.Explosive ? ColorFx.Pulse(ExplosiveA, ExplosiveB, step) : b.Color;
        if (b.HitFlash > 0 || b.BoomIn > 0) color = Color.White;
        if (dim < 1) color = ColorFx.Dim(color, dim);
        Fill(d, b.X, b.Y, Brick.Width, Brick.Height, color);
        if (b.HitFlash > 0 || b.BoomIn > 0) return;
        switch (b.Type)
        {
            case BrickType.Steel:
                Fill(d, b.X, b.Y, Brick.Width, 1, ColorFx.Dim(SteelEdge, dim));
                break;
            case BrickType.Gem when ColorFx.Twinkle(step, b.X):
                d.SetPixel(b.X + 1 + step / 8 % 4, b.Y + 1, Color.White);
                break;
            case BrickType.Tough when b.Hp == 1:
                d.SetPixel(b.X + 2, b.Y + 1, Color.FromArgb(58, 58, 68));
                d.SetPixel(b.X + 3, b.Y + 2, Color.FromArgb(58, 58, 68));
                break;
            case BrickType.Shield:
                // The bright underside is the side it breaks from.
                Fill(d, b.X, b.Y + Brick.Height - 1, Brick.Width, 1, ColorFx.Dim(ShieldEdge, dim));
                break;
            case BrickType.Regrow:
                Fill(d, b.X + 2, b.Y + 1, 2, 1, RegrowDark);
                break;
            case BrickType.Slider:
                d.SetPixel(b.X, b.Y + 1, ColorFx.Dim(SliderColor, dim * 0.45f));
                d.SetPixel(b.X + Brick.Width - 1, b.Y + 1, ColorFx.Dim(SliderColor, dim * 0.45f));
                break;
        }
    }

    private void DrawPortals(IDisplay d)
    {
        var portals = def.PortalList;
        for (var i = 0; i < portals.Length; i++)
        {
            var (x, y) = portals[i];
            var color = PortalColors[i % 2];
            d.DrawRectangle(x, y, 4, 4, ColorFx.Dim(color, 0.8f));
            // A pixel runs round the inside, so the pair look alive: clockwise into the way in, the other way out.
            var k = i % 2 == 0 ? step / 4 % 4 : 3 - step / 4 % 4;
            d.SetPixel(x + 1 + (k is 1 or 2 ? 1 : 0), y + 1 + (k >= 2 ? 1 : 0), Color.White);
        }
    }

    private void DrawNets(IDisplay d)
    {
        foreach (var p in players.Where(p => p.InPlay && p.Net > 0))
        {
            // Brighter with more charges. In 2P each player's net takes alternate dots.
            var color = ColorFx.Dim(mode == BreakoutMode.Solo ? Capsule.ColorOf(PowerUpKind.Net) : p.Color, 0.35f + p.Net * 0.2f);
            var start = mode == BreakoutMode.Solo ? 0 : p.Id * 2;
            var every = mode == BreakoutMode.Solo ? 2 : 4;
            for (var x = start; x < 64; x += every) d.SetPixel(x, 63, color);
        }
    }

    private void DrawBoss(IDisplay d, Boss b)
    {
        var x = (int)MathF.Round(b.X);
        var white = b.Flash > 0;
        switch (b.Kind)
        {
            case BossKind.Furnace:
                Fill(d, x, b.Y, b.W, b.H, white ? Color.White : Color.FromArgb(120, 34, 12));
                if (white) break;
                Fill(d, x, b.Y, b.W, 1, Color.FromArgb(170, 70, 30));
                for (var v = 3; v < b.W - 2; v += 5) d.SetPixel(x + v, b.Y - 1, step % 12 < 6 ? FireA : FireB); // Vent flames.
                Fill(d, x + 5, b.Y + 2, 3, 2, FireB); // Eyes.
                Fill(d, x + b.W - 8, b.Y + 2, 3, 2, FireB);
                Fill(d, x + 4, b.Y + 5, b.W - 8, 2, ColorFx.Pulse(FireA, ExplosiveB, step, 5)); // Grate.
                break;
            case BossKind.Warden:
                Fill(d, x, b.Y, b.W, b.H, white ? Color.White : Color.FromArgb(80, 44, 150));
                if (!white)
                {
                    Fill(d, x + 1, b.Y + 1, b.W - 2, 1, Color.FromArgb(150, 110, 230));
                    var eye = step % 90 < 84 ? Color.FromArgb(40, 224, 224) : Color.FromArgb(80, 44, 150); // Blinks.
                    Fill(d, x + b.W / 2 - 2, b.Y + 3, 4, 3, eye);
                }
                foreach (var s in b.Satellites.Where(s => s.Alive))
                    Fill(d, (int)MathF.Round(s.X), (int)MathF.Round(s.Y), Boss.SatelliteSize, Boss.SatelliteSize, ShieldEdge);
                break;
            default:
                var shell = b.PhaseTwo ? ColorFx.Pulse(Color.FromArgb(150, 40, 20), Color.FromArgb(110, 20, 14), step, 6) : SteelColor;
                Fill(d, x, b.Y, b.W, b.H, white ? Color.White : shell);
                if (white) break;
                Fill(d, x, b.Y, b.W, 1, SteelEdge);
                Fill(d, x + 3, b.Y + 2, b.W - 6, b.H - 4, Color.FromArgb(40, 10, 10));
                var core = ColorFx.Pulse(ExplosiveB, FireB, step, b.PhaseTwo ? 3 : 8);
                Fill(d, x + b.W / 2 - 3, b.Y + 3, 6, b.H - 6, core);
                break;
        }
    }

    private void DrawPicker(IDisplay d)
    {
        foreach (var b in bricks) DrawBrick(d, b, 0.45f);
        if (boss != null) Fill(d, (int)boss.X, boss.Y, boss.W, boss.H, Color.FromArgb(60, 20, 10));
        var world = Levels.Worlds[pickWorld];
        Fill(d, 0, 40, 64, 18, Color.Black);
        TinyFont.DrawCentered(d, 32, 42, Color.White, $"WORLD {pickWorld + 1}");
        TinyFont.DrawCentered(d, 32, 50, world.Color, world.Name);
        var blink = step % 30 < 20;
        if (pickWorld > 0 && blink) TinyFont.Draw(d, 2, 46, HudColor, "<");
        if (pickWorld < unlockedWorld && blink) TinyFont.Draw(d, 59, 46, HudColor, ">");
        TinyFont.DrawCentered(d, 32, 0, HudColor, "PICK A WORLD");
    }

    private void DrawHud(IDisplay d)
    {
        for (var x = 0; x < 64; x += 2) d.SetPixel(x, PlayTop, HudColor);
        if (boss != null)
        {
            // The boss's health replaces the dotted line.
            var width = (int)MathF.Ceiling(64f * boss.Hp / boss.MaxHp);
            Fill(d, 0, PlayTop, width, 1, boss.PhaseTwo ? FireB : ExplosiveB);
        }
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
