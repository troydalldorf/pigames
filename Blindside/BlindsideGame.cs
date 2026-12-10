using System.Diagnostics;
using Core;
using Core.Display;

namespace Blindside;

/// <summary>
/// A first-person duel in a generated maze, on a split panel. Player 1 sits at the bottom edge and
/// sees the bottom half; player 2 sits at the top edge and sees the top half, turned to face them.
/// Three hits wrecks a player, who comes back two seconds later as far from the other as the maze
/// allows. First to five wins. Speeds come from a clock, not from how long a frame takes.
/// </summary>
public sealed class BlindsideGame : IDuoPlayableGameElement, IOwnButtonLights
{
    public const int TickRate = 30;
    public const double Step = 1.0 / TickRate;
    public const int WinningScore = 5;
    public const int MaxHealth = 3;
    public const double MoveSpeed = 2.6;   // tiles a second
    public const double TurnSpeed = 2.6;   // radians a second
    public const double Reload = 0.45;     // seconds between shots
    public const double RespawnDelay = 2;  // seconds
    private const double Radius = 0.22;    // how close a player gets to a wall
    private const double Personal = 0.5;   // how close two players get to each other
    private const double TargetHalfWidth = 0.32;
    private const double EndPause = 2;     // seconds to see the last wreck before the game-over screen

    private readonly Func<double> milliseconds;
    private readonly Random rng;
    private readonly Renderer renderer = new();
    private double previous, accumulated, endLeft = -1;

    public BlindsideGame() : this(() => Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency), Environment.TickCount) { }

    public BlindsideGame(Func<double> milliseconds, int seed)
    {
        this.milliseconds = milliseconds;
        previous = milliseconds();
        rng = new Random(seed);
        Maze = new Maze(rng);
        Players = new[] { new Player(0), new Player(1) };
        for (int i = 0; i < 2; i++)
        {
            var (x, y) = Maze.Spawns[i];
            Players[i].Place(x + 0.5, y + 0.5, Maze.OpenFacing(x, y));
        }
    }

    public Maze Maze { get; }
    public Player[] Players { get; }
    public double Clock { get; private set; }
    public GameOverState State { get; private set; }

    public void HandleInput(IPlayerConsole console) => Read(Players[0], console);

    // Player 2's controls are first person too, so their stick needs no flipping: up is always forward.
    public void Handle2PInput(IPlayerConsole console) => Read(Players[1], console);

    private void Read(Player p, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        p.Forward = (stick.IsUp() ? 1 : 0) - (stick.IsDown() ? 1 : 0);
        p.Turn = (stick.IsRight() ? 1 : 0) - (stick.IsLeft() ? 1 : 0);
        p.Strafing = (buttons & Buttons.Blue) != 0;
        p.Trigger = (buttons & Buttons.Green) != 0;

        bool playing = State == GameOverState.None && endLeft < 0 && !p.Dead;
        var lights = (playing && p.Cooldown <= 0, playing);
        if (p.Lights != lights)
        {
            console.LightButtons(false, lights.Item1, lights.Item2, false);
            p.Lights = lights;
        }
    }

    public void Update()
    {
        const double stepMs = 1000.0 / TickRate;
        double now = milliseconds();
        double elapsed = now - previous;
        previous = now;
        if (elapsed > 250) // The runner stops calling Update on the pause screen.
        {
            elapsed = stepMs;
            foreach (var p in Players) p.Lights = null;
        }
        accumulated += Math.Max(0, elapsed);
        while (accumulated + 0.000001 >= stepMs && State == GameOverState.None)
        {
            accumulated -= stepMs;
            Tick();
        }
    }

    private void Tick()
    {
        Clock += Step;
        foreach (var p in Players) p.Countdown(Step);

        if (endLeft >= 0)
        {
            endLeft -= Step;
            if (endLeft < 0)
                State = Players[0].Frags >= WinningScore ? GameOverState.Player1Wins : GameOverState.Player2Wins;
            return;
        }

        foreach (var p in Players)
        {
            if (p.Dead)
            {
                p.RespawnIn -= Step;
                if (p.RespawnIn <= 0) Respawn(p);
                continue;
            }
            Move(p, Other(p));
            if (p.Trigger && p.Cooldown <= 0) Fire(p, Other(p));
        }
    }

    private Player Other(Player p) => Players[1 - p.Index];

    private void Move(Player p, Player other)
    {
        if (!p.Strafing) p.Angle += p.Turn * TurnSpeed * Step;
        int side = p.Strafing ? p.Turn : 0;
        if (p.Forward == 0 && side == 0) return;
        double c = Math.Cos(p.Angle), s = Math.Sin(p.Angle), speed = MoveSpeed * Step;
        double dx = (c * p.Forward - s * side) * speed, dy = (s * p.Forward + c * side) * speed;
        if (side != 0 && p.Forward != 0)
        {
            dx /= Math.Sqrt(2);
            dy /= Math.Sqrt(2);
        }
        double oldX = p.X, oldY = p.Y;
        Slide(p, dx, dy);
        if (!other.Dead && Distance(p, other) < Personal)
        {
            p.X = oldX;
            p.Y = oldY;
        }
    }

    // Move along each axis separately so players slide along walls instead of sticking.
    private void Slide(Player p, double dx, double dy)
    {
        double nx = p.X + dx, ex = Math.Sign(dx) * Radius;
        if (!Maze.IsWall(nx + ex, p.Y - Radius) && !Maze.IsWall(nx + ex, p.Y + Radius)) p.X = nx;
        double ny = p.Y + dy, ey = Math.Sign(dy) * Radius;
        if (!Maze.IsWall(p.X - Radius, ny + ey) && !Maze.IsWall(p.X + Radius, ny + ey)) p.Y = ny;
    }

    private void Fire(Player shooter, Player target)
    {
        shooter.Cooldown = Reload;
        shooter.Flash = 0.12;
        if (target.Dead) return;
        double d = Distance(shooter, target);
        double off = Math.Abs(AngleDiff(shooter.Angle, Math.Atan2(target.Y - shooter.Y, target.X - shooter.X)));
        if (off > Math.Atan2(TargetHalfWidth, d) + 0.02 || !LineOfSight(shooter, target)) return;

        shooter.HitMarker = 0.15;
        target.Health--;
        target.Hurt = 0.25;
        if (target.Health > 0) return;
        target.Dead = true;
        target.RespawnIn = RespawnDelay;
        shooter.Frags++;
        if (shooter.Frags >= WinningScore) endLeft = EndPause;
    }

    private void Respawn(Player p)
    {
        var other = Other(p);
        var from = Maze.DistancesFrom((int)other.X, (int)other.Y);
        (int X, int Y) best = Maze.Spawns[p.Index];
        double bestScore = double.MinValue;
        // Far from the other player, with a little randomness so spawns aren't predictable.
        foreach (var t in Maze.OpenTiles())
        {
            double score = from[t.X, t.Y] + rng.NextDouble() * 4;
            if (score > bestScore)
            {
                bestScore = score;
                best = t;
            }
        }
        p.Place(best.X + 0.5, best.Y + 0.5, Maze.OpenFacing(best.X, best.Y));
    }

    public bool LineOfSight(Player a, Player b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        int n = (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) * 5);
        for (int i = 1; i < n; i++)
            if (Maze.IsWall(a.X + dx * i / n, a.Y + dy * i / n)) return false;
        return true;
    }

    public static double Distance(Player a, Player b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public static double AngleDiff(double from, double to)
    {
        double d = (to - from) % (2 * Math.PI);
        if (d > Math.PI) d -= 2 * Math.PI;
        if (d < -Math.PI) d += 2 * Math.PI;
        return d;
    }

    public void Draw(IDisplay display)
    {
        renderer.Draw(display, Players[0], Players[1], Maze, Clock, endLeft >= 0);
        renderer.Draw(new RotatedDisplay(display), Players[1], Players[0], Maze, Clock, endLeft >= 0);
    }
}

public sealed class Player
{
    internal Player(int index) => Index = index;

    public int Index { get; }
    public double X { get; internal set; }
    public double Y { get; internal set; }
    public double Angle { get; internal set; }
    public int Health { get; internal set; } = BlindsideGame.MaxHealth;
    public int Frags { get; internal set; }
    public bool Dead { get; internal set; }
    public double Cooldown { get; internal set; }
    internal double RespawnIn, Flash, Hurt, HitMarker;
    internal int Forward, Turn;
    internal bool Strafing, Trigger;
    internal (bool Green, bool Blue)? Lights;

    internal void Place(double x, double y, double angle)
    {
        X = x;
        Y = y;
        Angle = angle;
        Health = BlindsideGame.MaxHealth;
        Dead = false;
        Cooldown = 0;
    }

    internal void Countdown(double step)
    {
        Cooldown = Math.Max(0, Cooldown - step);
        Flash = Math.Max(0, Flash - step);
        Hurt = Math.Max(0, Hurt - step);
        HitMarker = Math.Max(0, HitMarker - step);
    }
}
