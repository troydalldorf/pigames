using System.Drawing;
using Core;
using Core.Display;
using Core.Fonts;
using Core.Scores;
using Core.Sounds;
using FlappyBird.Bits;

namespace FlappyBird;

public partial class FlappyBirdGame : IPlayableGameElement, IHighScoreGame
{
    private const int BirdX = 16;
    internal const int GroundY = 58;
    private const int Spacing = 36;
    private const float Gravity = 0.39f;
    private const float FlapSpeed = -2.95f;
    private const int CrashFrames = 17;

    private enum Phase { Ready, Flying, Crashed }
    private Phase phase;
    private readonly IFont promptFont;
    private readonly Random random = new();
    private readonly Queue<PipeColumn> pipes = new();
    private Buttons previousButtons;
    private bool flapPending;
    private int frame, crashAge, wingAge, scorePulse;
    private int generated, cleared, lastAward, lastCenter = 29;
    private float birdY = 30, velocity, distance;

    public FlappyBirdGame(IFontFactory fontFactory)
    {
        promptFont = fontFactory.GetFont(LedFontType.Font4x6);
        for (int i = 0; i < 3; i++)
            AddPipe(64 + i * Spacing);
    }

    public string HighScoreKey => "flappy-bird";
    public string HighScoreTitle => "FLAPPY BIRD";
    public int FinalScore { get; private set; }
    public GameOverState State => phase == Phase.Crashed && crashAge >= CrashFrames
        ? GameOverState.EndOfGame : GameOverState.None;

    public void HandleInput(IPlayerConsole player1Console)
    {
        var buttons = player1Console.ReadButtons() & (Buttons.Green | Buttons.Red | Buttons.Blue);
        flapPending |= (buttons & ~previousButtons) != Buttons.None;
        previousButtons = buttons;
    }

    private void AddPipe(float x)
    {
        // Limit the climb between gates even after the course reaches full difficulty.
        int gap = Math.Max(18, 28 - 2 * (generated / 4));
        int margin = 5 + gap / 2;
        int center = generated == 0 ? lastCenter : random.Next(
            Math.Max(margin, lastCenter - 8), Math.Min(GroundY - margin, lastCenter + 8) + 1);
        generated++;
        pipes.Enqueue(new PipeColumn(x, center, gap, generated % 5 == 0));
        lastCenter = center;
    }

    public void Update()
    {
        frame++;
        bool flap = flapPending;
        flapPending = false;

        if (phase == Phase.Crashed)
        {
            if (crashAge < CrashFrames)
            {
                crashAge++;
                velocity = Math.Min(4, velocity + Gravity);
                birdY = Math.Min(GroundY - 4, birdY + velocity);
            }
            return;
        }

        if (phase == Phase.Ready)
        {
            birdY = 30 + 1.5f * MathF.Sin(frame * 0.19f);
            distance += 0.55f;
            if (!flap) return;
            phase = Phase.Flying;
        }

        if (flap)
        {
            velocity = FlapSpeed;
            wingAge = 0;
            Sfx.PlayVaried(Sfx.Flap);
        }
        else wingAge++;

        velocity = Math.Min(3.6f, velocity + Gravity);
        birdY += velocity;
        if (birdY < 3)
        {
            birdY = 3;
            velocity = 0;
        }

        // The body is solid. Wing tips, tail feathers and beak can brush the rim.
        var body = new Rectangle(BirdX - 2, (int)MathF.Round(birdY) - 2, 5, 5);
        float speed = 1.1f + 0.08f * Math.Min(cleared / 4, 6);
        distance += speed;
        foreach (var pipe in pipes) pipe.X -= speed;

        if (body.Bottom >= GroundY || pipes.Any(pipe => pipe.Hits(body)))
        {
            phase = Phase.Crashed;
            velocity = -1;
            Sfx.Play(Sfx.Crash, 0.7f);
            return;
        }

        if (scorePulse > 0) scorePulse--;
        foreach (var pipe in pipes)
        {
            var ringBefore = pipe.RingCollected;
            pipe.TryCollectRing(body);
            if (!ringBefore && pipe.RingCollected) Sfx.Play(Sfx.Pickup);
            if (!pipe.Passed && pipe.Right <= body.Left)
            {
                pipe.Passed = true;
                cleared++;
                lastAward = pipe.RingCollected ? 2 : 1;
                FinalScore += lastAward;
                scorePulse = 10;
                Sfx.Play(Sfx.Score, 0.7f, lastAward == 2 ? 1.25f : 1);
            }
        }

        if (pipes.Peek().Right <= 0)
        {
            pipes.Dequeue();
            AddPipe(pipes.Last().X + Spacing);
        }
    }
}
