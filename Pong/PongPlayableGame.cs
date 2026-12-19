using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Sounds;

namespace Pong;

/// <summary>
/// Pulse Pong: two-player Pong, one player at each end. Every third return is a gold pulse shot.
/// The ball speeds up through the whole rally, and after 16 returns the paddles start to narrow.
/// Past the 24th return the speed keeps climbing until steep shots can't be reached, so no rally
/// lasts for ever.
///
/// Runs in fixed ticks timed by a clock, so its speed doesn't depend on the frame rate. The tick
/// rate is twice the 21 frames a second it measured on the box, with every speed halved, so it
/// plays as it did when it moved per frame.
/// </summary>
public class PongPlayableGame : IDuoPlayableGameElement, IClockTimed
{
    public const int TicksPerSecond = 42;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const double EffectMs = 50;
    private const int CourtSize = 64;
    private const int FullPaddleWidth = 11;
    private const int NarrowestPaddle = 7;
    private const int PaddleHeight = 2;
    private const int TopPaddleY = 3;
    private const int BottomPaddleY = CourtSize - TopPaddleY - PaddleHeight;
    private const int BallSize = 2;
    private const int MaxBallX = CourtSize - BallSize;
    private const int WinningScore = 7;
    private const int ServeTicks = 64;
    private static readonly Color Cyan = Color.FromArgb(34, 221, 248);
    private static readonly Color Pink = Color.FromArgb(255, 66, 142);
    private static readonly Color Gold = Color.FromArgb(255, 196, 51);
    private static readonly Color CourtLine = Color.FromArgb(21, 31, 58);

    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Particles particles = new(gravity: 0, maxParticles: 70);
    private readonly Trail trail = new(length: 5);
    private readonly HitStop hitStop = new();
    private Ring? wave;
    private double lastMs = double.NaN, accumulatedMs;
    private readonly MusicLoop music = new();
    private float bottomX = (CourtSize - FullPaddleWidth) / 2f;
    private float topX = (CourtSize - FullPaddleWidth) / 2f;
    private int bottomMove, topMove;
    private int bottomScore, topScore;
    private float ballX, ballY, vx, vy;
    private int rally, serveCountdown, tick;
    private Color ballColor;

    public PongPlayableGame(Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        PrepareServe(this.random.Next(2) == 0);
    }

    public GameOverState State => serveCountdown > 0 ? GameOverState.None
        : bottomScore == WinningScore ? GameOverState.Player1Wins
        : topScore == WinningScore ? GameOverState.Player2Wins
        : GameOverState.None;

    // Read-only views, for tests and tools.
    public int Ticks => tick;
    public int Rally => rally;
    public int PaddleWidth => rally < 16 ? FullPaddleWidth : Math.Max(NarrowestPaddle, FullPaddleWidth - (rally - 12) / 4);
    public float BallX => ballX;
    public float BallY => ballY;
    public float BallVx => vx;
    public float BallVy => vy;
    public float BottomX => bottomX;
    public float TopX => topX;
    public int Score(int player) => player == 0 ? bottomScore : topScore;

    /// <summary>Ball speed, in pixels per tick, after <paramref name="rally"/> returns.</summary>
    public static float SpeedAfter(int rally, bool pulse)
    {
        // Fast to the 10th return, gently to the 24th, then on and on until steep shots can't be reached.
        var speed = rally <= 10 ? 0.85f + 0.06f * rally
            : rally <= 24 ? 1.45f + 0.02f * (rally - 10)
            : Math.Min(3f, 1.73f + 0.03f * (rally - 24));
        return speed + (pulse ? 0.45f : 0);
    }

    public void HandleInput(IPlayerConsole console) => bottomMove = Direction(console.ReadJoystick());

    // The top player faces the court from the opposite end, so their left is the screen's right.
    public void Handle2PInput(IPlayerConsole console) => topMove = -Direction(console.ReadJoystick());

    private static int Direction(JoystickDirection stick) => stick.IsRight() ? 1 : stick.IsLeft() ? -1 : 0;

    private void PrepareServe(bool towardBottom)
    {
        ballX = ballY = MaxBallX / 2f;
        vx = (0.22f + random.NextSingle() * 0.3f) * (random.Next(2) == 0 ? -1 : 1);
        vy = towardBottom ? 0.7f : -0.7f;
        rally = 0;
        // The paddles are back to full width: keep them inside the court.
        bottomX = Math.Min(bottomX, CourtSize - FullPaddleWidth);
        topX = Math.Min(topX, CourtSize - FullPaddleWidth);
        ballColor = towardBottom ? Cyan : Pink;
        serveCountdown = ServeTicks;
        trail.Clear();
    }

    private double effectMs;

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - TickMs;
        var elapsed = Math.Min(200, now - lastMs);
        accumulatedMs += elapsed;
        lastMs = now;

        // Effects step 20 times a second, the frame rate they were tuned at on the box.
        effectMs += elapsed;
        for (var e = 0; effectMs >= EffectMs && e < 4; e++)
        {
            effectMs -= EffectMs;
            particles.Update();
            wave?.Update();
        }
        effectMs = Math.Min(effectMs, EffectMs);

        var ticks = (int)(accumulatedMs / TickMs);
        accumulatedMs -= ticks * TickMs;
        for (var i = 0; i < Math.Min(ticks, 8); i++) Tick();
        PlayMusic();
    }

    /// <summary>Faster as the rally goes on; softer before a serve.</summary>
    private void PlayMusic()
    {
        if (State == GameOverState.None && bottomScore < WinningScore && topScore < WinningScore)
            music.Play(PulsePongMusic.Rally, PulsePongMusic.Pace(rally), serveCountdown > 0 ? 0.4f : 0.6f);
    }

    private void Tick()
    {
        tick++;
        var width = PaddleWidth;
        bottomX = Math.Clamp(bottomX + bottomMove, 0, CourtSize - width);
        topX = Math.Clamp(topX + topMove, 0, CourtSize - width);
        if (serveCountdown > 0)
        {
            serveCountdown--;
            return;
        }
        if (State != GameOverState.None || hitStop.Consume()) return;

        if (tick % 2 == 0) trail.Push(ballX, ballY);
        // Keep collision steps within one pixel even on the fastest pulse shot.
        var steps = (int)MathF.Ceiling(Math.Max(Math.Abs(vx), Math.Abs(vy)));
        for (var i = 0; i < steps; i++)
        {
            var previousY = ballY;
            ballX += vx / steps;
            ballY += vy / steps;
            if (ballX < 0 || ballX > MaxBallX)
            {
                ballX = ballX < 0 ? -ballX : 2 * MaxBallX - ballX;
                vx = -vx;
                Sfx.PlayVaried(Sfx.Wall, 0.7f);
                Spray(ballX, ballY, ballColor, 4, Math.Sign(vx), 0);
            }

            var towardBottom = vy > 0;
            var faceY = towardBottom ? BottomPaddleY - BallSize : TopPaddleY + PaddleHeight;
            var crossesFace = towardBottom ? previousY < faceY && ballY >= faceY
                : previousY > faceY && ballY <= faceY;
            var paddleX = towardBottom ? bottomX : topX;
            if (crossesFace && ballX + BallSize > paddleX && ballX < paddleX + width)
            {
                ReturnBall(paddleX, width, faceY, towardBottom);
                return;
            }

            if (ballY < 0 || ballY > CourtSize - BallSize)
            {
                ScorePoint(bottomWon: ballY < 0);
                return;
            }
        }
    }

    private void ReturnBall(float paddleX, int width, int faceY, bool fromBottom)
    {
        rally++;
        var pulse = rally % 3 == 0;
        var offset = (ballX + BallSize / 2f - paddleX - width / 2f) / (width / 2f);
        var angle = Math.Clamp(offset, -1f, 1f) * MathF.PI / 3;
        var speed = SpeedAfter(rally, pulse);
        ballY = faceY;
        vx = MathF.Sin(angle) * speed;
        vy = MathF.Cos(angle) * speed * (fromBottom ? -1 : 1);
        Sfx.Play(pulse ? PongSounds.Pulse : Sfx.Paddle, pitch: Math.Min(1.4f, 1 + rally * 0.015f));
        ballColor = pulse ? Gold : fromBottom ? Cyan : Pink;
        Spray(ballX, ballY, ballColor, pulse ? 14 : 6, 0, Math.Sign(vy));
        if (pulse)
        {
            StartWave(ballX, ballY, Gold, 13);
            hitStop.Trigger(4);
        }
        // The paddles have just narrowed: show where they lost their edge.
        if (rally >= 16 && PaddleWidth < width)
        {
            Sfx.Play(Sfx.PowerDown, 0.6f);
            Spray(bottomX + PaddleWidth, BottomPaddleY, Cyan, 3, 1, 0);
            Spray(topX + PaddleWidth, TopPaddleY, Pink, 3, 1, 0);
        }
    }

    private void ScorePoint(bool bottomWon)
    {
        if (bottomWon) bottomScore++;
        else topScore++;
        Sfx.Play(Sfx.Score);
        var color = bottomWon ? Cyan : Pink;
        var goalY = bottomWon ? 0 : CourtSize - 1;
        StartWave(ballX, goalY, color, 25);
        Spray(ballX, goalY, color, 18, 0, bottomWon ? 1 : -1);
        particles.Fling(ballX, goalY, bottomWon ? 5 : 58, bottomWon ? 38 : 25, color, 7);
        PrepareServe(towardBottom: !bottomWon);
    }

    private void StartWave(float x, float y, Color color, int radius) =>
        wave = new Ring(x, y, 1.4f, radius) { Color = color, AltColor = ColorFx.Dim(color, 0.45f) };

    private void Spray(float x, float y, Color color, int count, int pushX, int pushY)
    {
        for (var i = 0; i < count; i++)
        {
            var angle = random.NextSingle() * MathF.Tau;
            var speed = 0.4f + random.NextSingle();
            particles.Add(x, y, MathF.Cos(angle) * speed + pushX * 0.8f,
                MathF.Sin(angle) * speed + pushY * 0.8f, color, random.Next(6, 14));
        }
    }

    public void Draw(IDisplay display)
    {
        for (var x = 1; x < CourtSize; x += 6)
            display.DrawLine(x, 31, x + 1, 31, CourtLine);
        TinyFont.Draw(display, 4, 36, ColorFx.Dim(Cyan, 0.65f), bottomScore.ToString());
        TinyFont.Draw(new RotatedDisplay(display), 4, 36, ColorFx.Dim(Pink, 0.65f), topScore.ToString());
        wave?.Draw(display);
        particles.Draw(display);
        trail.Draw(display, ballColor, BallSize);
        DrawPaddle(display, (int)MathF.Round(bottomX), BottomPaddleY, Cyan);
        DrawPaddle(display, (int)MathF.Round(topX), TopPaddleY, Pink);

        if (bottomScore == WinningScore || topScore == WinningScore) return;
        if (serveCountdown > 0)
        {
            // A shrinking pair of brackets marks the serve; the arrow points to the receiver.
            var gap = 3 + serveCountdown / 8;
            display.DrawLine(31 - gap, 29, 31 - gap, 34, ballColor);
            display.DrawLine(32 + gap, 29, 32 + gap, 34, ballColor);
            var tip = vy > 0 ? 38 : 25;
            var wing = tip - Math.Sign(vy) * 2;
            display.DrawLine(29, wing, 31, tip, ballColor);
            display.DrawLine(31, tip, 33, wing, ballColor);
        }
        display.DrawRectangle((int)MathF.Round(ballX), (int)MathF.Round(ballY),
            BallSize, BallSize, Color.White, Color.White);
    }

    private void DrawPaddle(IDisplay display, int x, int y, Color color)
    {
        var width = PaddleWidth;
        display.DrawRectangle(x, y, width, PaddleHeight, color, color);
        // Gold segments warn both players that the next return will pulse.
        for (var i = 0; i < rally % 3; i++)
        {
            var start = x + 2 + 4 * i;
            if (start + 2 < x + width) display.DrawLine(start, y, start + 2, y, Gold);
        }
    }
}
