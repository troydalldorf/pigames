using System.Diagnostics;
using Core;
using Core.Scores;
using Core.Sounds;

namespace Scaffold;

public sealed partial class ScaffoldGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    // Rows count up from the ground. Coordinates are sprite centers in X and soles in Y.
    private readonly record struct Girder(int Left, int Right, int Top, int Slope)
    {
        public int Surface(float x) => Top + (Slope switch
        {
            1 => (int)x / 20,
            -1 => (63 - (int)x) / 20,
            _ => 0
        });
        public bool Supports(float x) => x >= Left && x <= Right;
    }

    private readonly record struct Ladder(int Row, int X);
    private static readonly Girder[] SpoolGirders =
    {
        new(1, 62, 58, -1), new(1, 57, 45, 1), new(6, 62, 32, -1),
        new(1, 57, 19, 1), new(32, 54, 11, 0)
    };
    private static readonly Ladder[] SpoolLadders = { new(0, 50), new(1, 12), new(2, 50), new(3, 36) };
    private static readonly Girder[] RivetGirders =
    {
        new(2, 61, 60, 0), new(4, 59, 47, 0), new(6, 57, 34, 0), new(8, 55, 21, 0)
    };
    private static readonly Ladder[] RivetLadders =
    {
        new(0, 10), new(0, 53), new(1, 15), new(1, 48), new(2, 11), new(2, 52)
    };
    private const int LeftRivet = 21, RightRivet = 42;
    private enum Phase { Ready, Playing, Hit, Cleared }
    private Phase phase;
    private int countdown, tick, stage = 1, lives = 3, throwIn, removed;
    private bool Rivets => stage % 2 == 0;
    private Girder[] Girders => Rivets ? RivetGirders : SpoolGirders;
    private Ladder[] Ladders => Rivets ? RivetLadders : SpoolLadders;
    private int Difficulty => Math.Min(6, (stage - 1) / 2);

    private float x, y, vy;
    private int row, facing = 1, walkFrame, safeRivet = -1;
    private Ladder? climbing;
    private bool airborne, falling, jumpHeld, jumpPressed;
    private JoystickDirection stick;
    private readonly List<Spool> spools = new();
    private readonly List<Spark> sparks = new();

    private sealed class Spool
    {
        public float X, Y;
        public int Row = 3;
        public bool Dropping, Scored;
    }

    private sealed class Spark
    {
        public int Row;
        public float X;
        public int Direction;
    }

    private const double StepMs = 1000.0 / 30;
    private readonly Func<double> clockMs;
    private double previousMs, accumulated;
    private readonly bool versus;
    private float craneX;
    private int rungAt = -99;
    private int craneMove, score;
    private bool rollPressed, dropPressed;
    private Buttons craneHeld;
    private Buttons? jackLights, craneLights;

    public ScaffoldGame(bool versus = false, Func<double>? clockMs = null)
    {
        this.versus = versus;
        this.clockMs = clockMs ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
        previousMs = this.clockMs();
        StartLife();
    }

    public int FinalScore => versus ? 0 : score;
    public string HighScoreKey => "scaffold";
    public string HighScoreTitle => "SCAFFOLD";
    public GameOverState State { get; private set; }

    private void StartLife()
    {
        x = 6;
        row = 0;
        y = Girders[row].Surface(x) - 1;
        vy = 0;
        facing = 1;
        climbing = null;
        airborne = falling = false;
        safeRivet = -1;
        spools.Clear();
        sparks.Clear();
        if (Rivets)
            for (var i = 1; i < Girders.Length; i++)
                sparks.Add(new Spark { Row = i, X = i % 2 == 1 ? 38 : 25, Direction = i % 2 == 1 ? 1 : -1 });
        craneX = 7;
        throwIn = versus ? 0 : 15;
        phase = Phase.Ready;
        countdown = versus ? 90 : 54;
    }

    public void HandleInput(IPlayerConsole console)
    {
        stick = console.ReadJoystick();
        var green = console.ReadButtons().IsGreenPushed();
        jumpPressed |= green && !jumpHeld;
        jumpHeld = green;
        ShowLights(console, ref jackLights, phase == Phase.Playing && !airborne && climbing == null ? Buttons.Green : Buttons.None);
    }

    public void Handle2PInput(IPlayerConsole console)
    {
        if (!versus) return;
        var direction = console.ReadJoystick();
        // Player two faces the other side of the same girder.
        craneMove = direction.IsLeft() ? 1 : direction.IsRight() ? -1 : 0;
        var buttons = console.ReadButtons();
        var pressed = buttons & ~craneHeld;
        rollPressed |= pressed.IsGreenPushed();
        dropPressed |= pressed.IsBluePushed();
        craneHeld = buttons;
        var lights = Buttons.None;
        if (phase == Phase.Playing)
        {
            if (throwIn == 0) lights |= Buttons.Green;
            if (DropTarget().Spool != null) lights |= Buttons.Blue;
        }
        ShowLights(console, ref craneLights, lights);
    }

    private static void ShowLights(IPlayerConsole console, ref Buttons? last, Buttons lights)
    {
        if (last == lights) return;
        console.LightButtons(false, lights.IsGreenPushed(), lights.IsBluePushed(), false);
        last = lights;
    }

    public void Update()
    {
        var now = clockMs();
        var elapsed = now - previousMs;
        previousMs = now;
        if (elapsed > 250)
        {
            // The runner owns the lamps while paused. Restore them on the next input poll.
            jackLights = craneLights = null;
            elapsed = StepMs;
        }
        accumulated += Math.Max(0, elapsed);
        while (accumulated >= StepMs - 1e-8)
        {
            Step();
            jumpPressed = rollPressed = dropPressed = false;
            accumulated -= StepMs;
        }
    }

    private void Step()
    {
        if (State != GameOverState.None) return;
        tick++;
        if (phase != Phase.Playing)
        {
            if (--countdown > 0) return;
            switch (phase)
            {
                case Phase.Ready: phase = Phase.Playing; break;
                case Phase.Hit:
                    if (lives == 0) State = versus ? GameOverState.Player2Wins : GameOverState.ScoreComplete;
                    else StartLife();
                    break;
                case Phase.Cleared:
                    if (versus) { State = GameOverState.Player1Wins; break; }
                    stage++;
                    removed = 0;
                    StartLife();
                    break;
            }
            return;
        }

        var previousX = x;
        MovePlayer();
        if (phase != Phase.Playing) return;
        if (Rivets) UpdateSparks();
        else UpdateSpools(previousX);
    }

    private void MovePlayer()
    {
        int dx = stick.IsRight() ? 1 : stick.IsLeft() ? -1 : 0;
        int dy = stick.IsDown() ? 1 : stick.IsUp() ? -1 : 0;
        if (!airborne && climbing == null && dy != 0 && !jumpPressed)
        {
            foreach (var ladder in Ladders)
                if (ladder.Row == (dy < 0 ? row : row - 1) && Math.Abs(ladder.X - x) <= 2)
                {
                    climbing = ladder;
                    x = ladder.X;
                    break;
                }
        }
        if (climbing is Ladder rail)
        {
            y += dy * 0.52f;
            if (dy != 0)
            {
                walkFrame++;
                if (tick - rungAt >= 5) { rungAt = tick; Sfx.PlayVaried(ScaffoldSounds.Rung); }
            }
            var upper = Girders[rail.Row + 1].Surface(x) - 1;
            var lower = Girders[rail.Row].Surface(x) - 1;
            if (y > upper && y < lower) return;
            row = y <= upper ? rail.Row + 1 : rail.Row;
            y = Girders[row].Surface(x) - 1;
            climbing = null;
            return;
        }

        if (dx != 0 && !falling)
        {
            facing = dx;
            walkFrame++;
            x = Math.Clamp(x + dx * 0.68f, 2, 61);
        }
        if (jumpPressed && !airborne)
        {
            vy = -1.42f;
            airborne = true;
            Sfx.Play(Sfx.Jump);
        }

        var surface = Girders[row].Surface(x) - 1;
        var rivet = Rivets ? RivetAt(x, row) : -1;
        if (safeRivet != rivet || airborne) safeRivet = -1;
        var supported = Girders[row].Supports(x) &&
            (rivet < 0 || safeRivet == rivet || (removed & (1 << rivet)) == 0);
        if (airborne)
        {
            y += vy;
            vy += 0.15f;
            if (vy > 0 && y >= surface && supported && !falling)
            {
                y = surface;
                airborne = false;
                Sfx.Play(Sfx.Land, 0.6f);
            }
            if (y > surface + 1) falling = true;
            if (y > surface + 8) Hit();
        }
        else if (!supported)
        {
            airborne = falling = true;
            vy = 0.3f;
        }
        else y = surface;

        if (airborne) return;
        if (rivet >= 0 && (removed & (1 << rivet)) == 0)
        {
            removed |= 1 << rivet;
            safeRivet = rivet;  // Give the player footing until they step off the loose bolt.
            score += 100;
            Sfx.PlayVaried(ScaffoldSounds.Rivet);
            if (removed == 0xff) ClearStage();
        }
        if (!Rivets && row == 4 && x >= 48) ClearStage();
    }

    private static int RivetAt(float px, int floor)
    {
        if (Math.Abs(px - LeftRivet) <= 1.5f) return floor * 2;
        if (Math.Abs(px - RightRivet) <= 1.5f) return floor * 2 + 1;
        return -1;
    }

    private void UpdateSpools(float previousX)
    {
        craneX = Math.Clamp(craneX + craneMove * 0.42f, 7, 43);
        if (dropPressed && DropTarget() is (Spool target, int ladderX))
        {
            target.X = ladderX;
            target.Row--;
            target.Dropping = true;
            Sfx.Play(Sfx.Thud, 0.7f);
        }
        if (throwIn > 0) throwIn--;
        if (throwIn == 0 && (!versus || rollPressed))
        {
            var startX = craneX + 6;
            spools.Add(new Spool { X = startX, Y = Girders[3].Surface(startX) - 1 });
            Sfx.PlayVaried(ScaffoldSounds.Roll);
            throwIn = versus ? 70 : 96 - 7 * Difficulty;
        }
        var speed = 0.58f + 0.045f * Difficulty;
        for (int i = spools.Count - 1; i >= 0; i--)
        {
            var b = spools[i];
            var previousSpoolX = b.X;
            if (b.Dropping)
            {
                b.Y += 0.95f;
                if (b.Y >= Girders[b.Row].Surface(b.X) - 1)
                {
                    b.Y = Girders[b.Row].Surface(b.X) - 1;
                    b.Dropping = false;
                    if (Math.Abs(b.X - x) < 24) Sfx.Play(Sfx.Thud, 0.35f);
                }
            }
            else
            {
                int direction = Girders[b.Row].Slope;
                b.X += direction * speed;
                b.Y = Girders[b.Row].Surface(b.X) - 1;
                if (!Girders[b.Row].Supports(b.X))
                {
                    if (b.Row == 0)
                    {
                        spools.RemoveAt(i);
                        continue;
                    }
                    b.Row--;
                    b.Dropping = true;
                }
            }
            if (Touches(b.X, b.Y)) { Hit(); return; }
            if (!b.Scored && airborne && !falling && !b.Dropping && row == b.Row &&
                y < b.Y - 3 && (previousX - previousSpoolX) * (x - b.X) <= 0)
            {
                b.Scored = true;
                score += 100;
                Sfx.Play(Sfx.Score);
            }
        }
    }

    // The oldest eligible spool flashes cyan on the board and answers the blue button.
    private (Spool? Spool, int X) DropTarget()
    {
        foreach (var b in spools)
        {
            if (b.Dropping || b.Row == 0) continue;
            foreach (var ladder in SpoolLadders)
                if (ladder.Row == b.Row - 1 && Math.Abs(b.X - ladder.X) <= 3)
                    return (b, ladder.X);
        }
        return (null, 0);
    }

    private void UpdateSparks()
    {
        foreach (var spark in sparks)
        {
            var beam = Girders[spark.Row];
            spark.X += spark.Direction * (0.28f + 0.035f * Difficulty);
            if (spark.X < beam.Left + 2 || spark.X > beam.Right - 2) spark.Direction *= -1;
            if (Touches(spark.X, beam.Top - 1)) { Hit(); return; }
        }
    }

    private bool Touches(float hazardX, float bottom) =>
        Math.Abs(x - hazardX) < 2.7f && y > bottom - 3.4f && y - 4 < bottom;

    private void Hit()
    {
        lives--;
        Sfx.Play(Sfx.Die);
        phase = Phase.Hit;
        countdown = 30;
    }

    private void ClearStage()
    {
        score += 500 * (Difficulty + 1);
        Sfx.Play(Sfx.LevelUp);
        phase = Phase.Cleared;
        countdown = 54;
    }
}
