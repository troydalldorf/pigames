using System.Drawing;
using Core;
using Core.Scores;
using Core.Sounds;

namespace RallyX;

public sealed partial class RallyXGame : IPlayableGameElement, IHighScoreGame
{
    private enum Phase { Title, Ready, Driving, Crash, Clear }
    private const int FullTank = 1800, SmokeCost = 90;
    private static readonly Point[] Steps = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };

    private sealed class Car
    {
        public int X, Y, Heading, Stun;
        public Point Cell => new(X / Course.Tile, Y / Course.Tile);
        public bool AtCenter => X % Course.Tile == Course.Tile / 2 && Y % Course.Tile == Course.Tile / 2;

        public Car(Point cell, int heading)
        {
            X = cell.X * Course.Tile + Course.Tile / 2;
            Y = cell.Y * Course.Tile + Course.Tile / 2;
            Heading = heading;
        }

        public void Move()
        {
            X += Steps[Heading].X;
            Y += Steps[Heading].Y;
        }
    }

    private sealed class Cloud
    {
        public readonly int X, Y;
        public Cloud(int x, int y) { X = x; Y = y; }
        public int Time = 85;
    }

    private Course course = new(1);
    private Car player;
    private readonly List<Car> rivals = new();
    private readonly List<Cloud> smoke = new();
    private readonly int[,] distance = new int[Course.Size, Course.Size];
    private Point distanceTarget = new(-1, -1);
    private Phase phase = Phase.Title;
    private int round = 1, lives = 3, fuel, tick, countdown, queued = -1, smokeDelay;
    private bool greenHeld, greenPressed, doublePoints;

    public RallyXGame() => player = new Car(course.Start, course.StartHeading);

    public int FinalScore { get; private set; }
    public string HighScoreKey => "rally-x";
    public string HighScoreTitle => "RALLY-X";
    public GameOverState State { get; private set; }

    public void HandleInput(IPlayerConsole console)
    {
        var green = console.ReadButtons().IsGreenPushed();
        greenPressed = green && !greenHeld;
        greenHeld = green;
        var stick = console.ReadJoystick();
        // On a diagonal, buffer the turn across the current lane.
        if (player.Heading % 2 == 1 && stick.IsUp()) queued = 0;
        else if (player.Heading % 2 == 1 && stick.IsDown()) queued = 2;
        else if (stick.IsLeft()) queued = 3;
        else if (stick.IsRight()) queued = 1;
        else if (stick.IsUp()) queued = 0;
        else if (stick.IsDown()) queued = 2;
    }

    public void Update()
    {
        if (State != GameOverState.None) return;
        tick++;
        switch (phase)
        {
            case Phase.Title:
                if (greenPressed)
                {
                    Sfx.Play(Sfx.Select);
                    StartLife();
                }
                break;
            case Phase.Ready:
                if (--countdown == 0)
                {
                    phase = Phase.Driving;
                    Sfx.Play(Sfx.Go, 0.8f);
                }
                break;
            case Phase.Crash:
                if (--countdown > 0) break;
                if (lives == 0) State = GameOverState.ScoreComplete;
                else StartLife();
                break;
            case Phase.Clear:
                if (--countdown > 0) break;
                course = new Course(++round);
                doublePoints = false;
                StartLife();
                break;
            case Phase.Driving:
                Drive();
                break;
        }
        greenPressed = false;
    }

    private void StartLife()
    {
        player = new Car(course.Start, course.StartHeading);
        rivals.Clear();
        for (var i = 0; i < Math.Min(round + 1, course.RivalStarts.Count); i++)
            rivals.Add(new Car(course.RivalStarts[i], -1));
        smoke.Clear();
        smokeDelay = 0;
        queued = -1;
        fuel = FullTank;
        distanceTarget = new Point(-1, -1);
        phase = Phase.Ready;
        countdown = 36;
    }

    private static Point Neighbor(Point cell, int heading) =>
        new(cell.X + Steps[heading].X, cell.Y + Steps[heading].Y);

    private void Drive()
    {
        if (smokeDelay > 0) smokeDelay--;
        if (greenPressed && smokeDelay == 0 && fuel > SmokeCost)
        {
            smoke.Add(new Cloud(player.X, player.Y));
            fuel -= SmokeCost;
            smokeDelay = 18;
            Sfx.Play(Sfx.Whoosh, 0.8f);
        }
        for (var i = smoke.Count - 1; i >= 0; i--)
            if (--smoke[i].Time == 0) smoke.RemoveAt(i);

        var centered = player.AtCenter;
        if (queued >= 0 && (centered || queued == (player.Heading + 2) % 4))
        {
            if (!centered || course.At(Neighbor(player.Cell, queued)) != '#')
            {
                player.Heading = queued;
                queued = -1;
            }
        }
        if (!centered || course.At(Neighbor(player.Cell, player.Heading)) != '#')
            player.Move();

        fuel--;
        if (fuel == 300) Sfx.Play(Sfx.Alarm, 0.8f);
        if (course.At(player.Cell) == 'o' || fuel == 0)
        {
            Crash();
            return;
        }

        if (player.AtCenter && course.Flags.Remove(player.Cell))
        {
            FinalScore += (10 - course.Flags.Count) * (doublePoints ? 200 : 100);
            Sfx.Play(Sfx.Coin, 0.9f, 0.85f + (9 - course.Flags.Count) * 0.05f);
            if (player.Cell == course.Special)
            {
                doublePoints = true;
                Sfx.Play(Sfx.PowerUp, 0.8f);
            }
            if (course.Flags.Count == 0)
            {
                FinalScore += fuel / 3;
                Sfx.Play(Sfx.LevelUp);
                phase = Phase.Clear;
                countdown = 55;
                return;
            }
        }

        if (player.Cell != distanceTarget) UpdateDistances();
        for (var i = 0; i < rivals.Count; i++)
        {
            var car = rivals[i];
            if (car.Stun > 0) { car.Stun--; continue; }
            // Stagger the red cars' steps and keep a small speed advantage for the player.
            if ((tick + i) % Math.Min(6, 3 + round / 2) != 0)
            {
                if (car.AtCenter) car.Heading = ChooseHeading(car, i);
                car.Move();
            }
            if (smoke.Any(puff => Math.Abs(puff.X - car.X) <= 4 && Math.Abs(puff.Y - car.Y) <= 4))
            {
                if (car.Stun == 0) Sfx.Play(Sfx.Zap, 0.6f);
                car.Stun = 45;
            }
            else if (Math.Abs(player.X - car.X) <= 3 && Math.Abs(player.Y - car.Y) <= 3)
            {
                Crash();
                return;
            }
        }
    }

    private void Crash()
    {
        lives--;
        Sfx.Play(Sfx.Crash, 0.8f);
        phase = Phase.Crash;
        countdown = 38;
    }

    private void UpdateDistances()
    {
        // All rivals share one shortest-path field, rebuilt when the blue car changes tiles.
        distanceTarget = player.Cell;
        Array.Clear(distance);
        var frontier = new Queue<Point>();
        frontier.Enqueue(distanceTarget);
        distance[distanceTarget.X, distanceTarget.Y] = 1;
        while (frontier.TryDequeue(out var cell))
        {
            for (var i = 0; i < Steps.Length; i++)
            {
                var next = Neighbor(cell, i);
                if (!course.SafeRoad(next) || distance[next.X, next.Y] != 0) continue;
                distance[next.X, next.Y] = distance[cell.X, cell.Y] + 1;
                frontier.Enqueue(next);
            }
        }
    }

    private int ChooseHeading(Car car, int index)
    {
        var best = -1;
        var bestCost = int.MaxValue;
        for (var i = 0; i < Steps.Length; i++)
        {
            var heading = (i + index) % Steps.Length;
            var next = Neighbor(car.Cell, heading);
            if (!course.SafeRoad(next)) continue;
            var cost = distance[next.X, next.Y];
            if (car.Heading >= 0 && heading == (car.Heading + 2) % 4) cost += 100;
            if (rivals.Any(other => other != car && other.Cell == next)) cost += 5;
            if (cost >= bestCost) continue;
            bestCost = cost;
            best = heading;
        }
        return best;
    }
}
