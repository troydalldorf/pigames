using Core;
using Core.Sounds;

namespace MoonbootMechanic;

public sealed partial class MoonbootGame : IPlayableGameElement
{
    private enum Phase { Title, Playing, Launch, OutOfTime }

    private const int Floor = 57, Catwalk = 26, WorldWidth = 400;
    private const int PlugX = 25, RocketX = 12, RobotTop = Floor - 7;
    private const int FramesPerSecond = 30;
    private const float WalkSpeed = 0.88f, Gravity = 0.24f;

    // Endpoints are inclusive. The spark plug sits over the closed grate at the launch pad.
    private readonly record struct Deck(int Left, int Right, int Top, bool Grate = false);
    private static readonly Deck[] Decks =
    {
        new(0, 90, Floor), new(103, 163, Floor), new(181, 241, Floor),
        new(258, 311, Floor), new(333, WorldWidth - 1, Floor),
        new(5, 17, Catwalk), new(18, 32, Catwalk, Grate: true), new(33, 89, Catwalk),
        new(99, 194, Catwalk), new(208, 297, Catwalk), new(309, 388, Catwalk)
    };

    private Phase phase;
    private float x = 22, feet = Floor, fallSpeed;
    private int facing = 1, move, tick, phaseAge, timeLeft = 90 * FramesPerSecond;
    private int checkpoint = 22, robotFlash;
    private bool grounded = true, jumpHeld, jumpPressed, pogo, hasPlug;
    private int RobotX => 353 + Math.Abs(tick % 120 - 60) / 3;
    private int Camera => Math.Clamp((int)x - 31, 0, WorldWidth - 64);
    public GameOverState State { get; private set; }

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        move = (stick.IsRight() ? 1 : 0) - (stick.IsLeft() ? 1 : 0);
        var buttons = console.ReadButtons();
        bool green = buttons.IsGreenPushed();
        jumpPressed |= green && !jumpHeld;
        jumpHeld = green;
        pogo = buttons.IsBluePushed();
    }

    public void Update()
    {
        phaseAge++;
        switch (phase)
        {
            case Phase.Title:
                if (jumpPressed)
                {
                    Sfx.Play(Sfx.Select);
                    Enter(Phase.Playing);
                }
                break;
            case Phase.Playing:
                tick++;
                if (robotFlash > 0) robotFlash--;
                Step();
                if (phase == Phase.Playing && --timeLeft == 0) Enter(Phase.OutOfTime);
                else if (phase == Phase.Playing && timeLeft <= 10 * FramesPerSecond && timeLeft % FramesPerSecond == 0)
                    Sfx.Play(timeLeft / FramesPerSecond % 2 == 0 ? Sfx.TickTock : Sfx.Tock);
                break;
            case Phase.Launch:
                if (phaseAge >= 85) State = GameOverState.Player1Wins;
                break;
            case Phase.OutOfTime:
                if (phaseAge >= 48) State = GameOverState.EndOfGame;
                break;
        }
        jumpPressed = false;
    }

    private void Enter(Phase next)
    {
        phase = next;
        phaseAge = 0;
    }

    private void Step()
    {
        if (move != 0) facing = move;
        x = Math.Clamp(x + move * WalkSpeed, 3, WorldWidth - 4);
        if (grounded && (pogo || jumpPressed))
        {
            fallSpeed = pogo ? -3.15f : -2.45f;
            Sfx.Play(pogo ? Sfx.BigJump : Sfx.Jump);
        }

        float previousFeet = feet;
        fallSpeed += Gravity;
        feet += fallSpeed;
        grounded = false;

        // Leave room above the helmet for the instrument strip.
        if (feet < 15)
        {
            feet = 15;
            fallSpeed = 0;
        }
        if (fallSpeed >= 0)
        {
            foreach (var deck in Decks)
            {
                if (deck.Grate && hasPlug) continue;
                if (x + 1 < deck.Left || x - 1 > deck.Right) continue;
                if (previousFeet > deck.Top || feet < deck.Top) continue;
                feet = deck.Top;
                if (fallSpeed > 1.5f) Sfx.Play(Sfx.Land, 0.7f);
                fallSpeed = 0;
                grounded = true;
                if (deck.Top == Floor && deck.Left > 0)
                    checkpoint = deck.Left + 5;
                break;
            }
        }

        // The service bot is a moving spring. Only landing boots-first with blue held
        // gives enough lift to reach the return catwalk.
        if (Math.Abs(x - RobotX) <= 5 && previousFeet <= RobotTop && feet >= RobotTop)
        {
            feet = RobotTop;
            fallSpeed = pogo ? -4.25f : -2.1f;
            grounded = false;
            robotFlash = 12;
            Sfx.Play(Sfx.Bounce, pitch: pogo ? 1.3f : 1);
        }
        if (feet > 72)
        {
            Sfx.Play(Sfx.Hurt);
            x = checkpoint;
            feet = Floor;
            fallSpeed = 0;
            grounded = true;
        }
        if (!hasPlug && Math.Abs(x - PlugX) <= 4 && feet <= Catwalk && feet >= Catwalk - 8)
        {
            hasPlug = true;
            Sfx.Play(Sfx.PowerUp);
        }
        if (hasPlug && Math.Abs(x - RocketX) <= 13 && grounded && feet == Floor)
        {
            Sfx.Play(Sfx.Launch);
            Enter(Phase.Launch);
        }
    }
}
