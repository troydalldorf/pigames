using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Pong;

public class PongPlayableGame : IDuoPlayableGameElement
{
    private const int CourtSize = 64;
    private const int PaddleWidth = 11;
    private const int PaddleHeight = 2;
    private const int TopPaddleY = 3;
    private const int BottomPaddleY = CourtSize - TopPaddleY - PaddleHeight;
    private const int BallSize = 2;
    private const int MaxBallX = CourtSize - BallSize;
    private const int WinningScore = 7;
    private const int ServeFrames = 32;
    private static readonly Color Cyan = Color.FromArgb(34, 221, 248);
    private static readonly Color Pink = Color.FromArgb(255, 66, 142);
    private static readonly Color Gold = Color.FromArgb(255, 196, 51);
    private static readonly Color CourtLine = Color.FromArgb(21, 31, 58);

    private readonly Particles particles = new(gravity: 0, maxParticles: 70);
    private readonly Trail trail = new(length: 5);
    private readonly HitStop hitStop = new();
    private Ring? wave;
    private int bottomX = (CourtSize - PaddleWidth) / 2;
    private int topX = CourtSize / 2 - PaddleWidth / 2;
    private int bottomScore, topScore;
    private float ballX, ballY, vx, vy;
    private int rally, serveCountdown;
    private Color ballColor;

    public PongPlayableGame() => PrepareServe(Random.Shared.Next(2) == 0);

    public GameOverState State => serveCountdown > 0 ? GameOverState.None
        : bottomScore == WinningScore ? GameOverState.Player1Wins
        : topScore == WinningScore ? GameOverState.Player2Wins
        : GameOverState.None;

    public void HandleInput(IPlayerConsole console) =>
        bottomX = MovePaddle(bottomX, console.ReadJoystick(), 2);

    // The top player faces the court from the opposite end.
    public void Handle2PInput(IPlayerConsole console) =>
        topX = MovePaddle(topX, console.ReadJoystick(), -2);

    private static int MovePaddle(int x, JoystickDirection stick, int step)
    {
        var delta = stick.IsRight() ? step : stick.IsLeft() ? -step : 0;
        return Math.Clamp(x + delta, 0, CourtSize - PaddleWidth);
    }

    private void PrepareServe(bool towardBottom)
    {
        ballX = ballY = MaxBallX / 2f;
        vx = (0.45f + Random.Shared.NextSingle() * 0.6f) * (Random.Shared.Next(2) == 0 ? -1 : 1);
        vy = towardBottom ? 1.4f : -1.4f;
        rally = 0;
        ballColor = towardBottom ? Cyan : Pink;
        serveCountdown = ServeFrames;
        trail.Clear();
    }

    public void Update()
    {
        particles.Update();
        wave?.Update();
        if (serveCountdown > 0)
        {
            serveCountdown--;
            return;
        }
        if (State != GameOverState.None || hitStop.Consume()) return;

        trail.Push(ballX, ballY);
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
                Spray(ballX, ballY, ballColor, 4, Math.Sign(vx), 0);
            }

            var towardBottom = vy > 0;
            var faceY = towardBottom ? BottomPaddleY - BallSize : TopPaddleY + PaddleHeight;
            var crossesFace = towardBottom ? previousY < faceY && ballY >= faceY
                : previousY > faceY && ballY <= faceY;
            var paddleX = towardBottom ? bottomX : topX;
            if (crossesFace && ballX + BallSize > paddleX && ballX < paddleX + PaddleWidth)
            {
                ReturnBall(paddleX, faceY, towardBottom);
                return;
            }

            if (ballY < 0 || ballY > CourtSize - BallSize)
            {
                ScorePoint(bottomWon: ballY < 0);
                return;
            }
        }
    }

    private void ReturnBall(int paddleX, int faceY, bool fromBottom)
    {
        rally++;
        var pulse = rally % 3 == 0;
        var offset = (ballX + BallSize / 2f - paddleX - PaddleWidth / 2f) / (PaddleWidth / 2f);
        var angle = Math.Clamp(offset, -1f, 1f) * MathF.PI / 3;
        var speed = Math.Min(2.9f, 1.7f + 0.12f * rally) + (pulse ? 0.9f : 0);
        ballY = faceY;
        vx = MathF.Sin(angle) * speed;
        vy = MathF.Cos(angle) * speed * (fromBottom ? -1 : 1);
        ballColor = pulse ? Gold : fromBottom ? Cyan : Pink;
        Spray(ballX, ballY, ballColor, pulse ? 14 : 6, 0, Math.Sign(vy));
        if (pulse)
        {
            StartWave(ballX, ballY, Gold, 13);
            hitStop.Trigger(2);
        }
    }

    private void ScorePoint(bool bottomWon)
    {
        if (bottomWon) bottomScore++;
        else topScore++;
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
            var angle = Random.Shared.NextSingle() * MathF.Tau;
            var speed = 0.4f + Random.Shared.NextSingle();
            particles.Add(x, y, MathF.Cos(angle) * speed + pushX * 0.8f,
                MathF.Sin(angle) * speed + pushY * 0.8f, color, Random.Shared.Next(6, 14));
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
        DrawPaddle(display, bottomX, BottomPaddleY, Cyan);
        DrawPaddle(display, topX, TopPaddleY, Pink);

        if (bottomScore == WinningScore || topScore == WinningScore) return;
        if (serveCountdown > 0)
        {
            // A shrinking pair of brackets marks the serve; the arrow points to the receiver.
            var gap = 3 + serveCountdown / 4;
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
        display.DrawRectangle(x, y, PaddleWidth, PaddleHeight, color, color);
        // Two gold segments warn both players that the next return will pulse.
        for (var i = 0; i < rally % 3; i++)
        {
            var start = x + 2 + 4 * i;
            display.DrawLine(start, y, start + 2, y, Gold);
        }
    }
}
