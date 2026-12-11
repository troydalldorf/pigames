using System.Diagnostics;
using System.Drawing;
using BomberMan.Bits;
using Core;
using Core.Effects;
using Core.Fonts;
using Core.Inputs;
using Core.Sounds;

namespace BomberMan;

public sealed partial class BombermanGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    private enum Phase { Ready, Playing, Result }
    private const double StepMs = 1000.0 / 30;
    private const int Fuse = 63, FireLife = 14, MoveDelay = 4;
    private const int FirstCollapse = 45 * 30, CollapseInterval = 5 * 30, Warning = 60;
    private const int ResultDuration = 65;
    private readonly Func<double> clock;
    private readonly bool solo;
    private readonly Random random;
    private readonly Player one = new(), two = new();
    private readonly List<Bomb> bombs = new();
    private readonly int[,] fireUntil = new int[Grid.Width, Grid.Height];
    private readonly JoystickDirection[,] fireAxis = new JoystickDirection[Grid.Width, Grid.Height];
    private readonly Particles debris = new(0.065f, 160);
    private readonly ScreenShake shake = new();
    private readonly List<Ring> waves = new();
    private double previous, accumulated;
    private Grid grid = null!;
    private Phase phase;
    private int round, countdown, tick, roundTime;
    private GameOverState roundResult;

    public BombermanGame(IFontFactory fontFactory) : this(false) { }

    public BombermanGame(bool solo, Func<double>? clockMs = null, Random? random = null)
    {
        this.solo = solo;
        this.random = random ?? new Random();
        clock = clockMs ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
        previous = clock();
        StartRound();
    }

    public GameOverState State { get; private set; }

    private void StartRound()
    {
        round++;
        roundTime = 0;
        grid = new Grid(random);
        repaint = true;
        one.StartAt(new Point(0, Grid.Height - 1));
        two.StartAt(new Point(Grid.Width - 1, 0));
        bombs.Clear();
        Array.Clear(fireUntil);
        waves.Clear();
        debris.Clear();
        shake.Stop();
        phase = Phase.Ready;
        countdown = round == 1 ? 78 : 35;
    }

    public void HandleInput(IPlayerConsole console) =>
        one.Read(console, CanPlant(one), phase == Phase.Playing);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (!solo) two.Read(new PlayerConsoleInversionDecorator(console), CanPlant(two), phase == Phase.Playing);
        else if (two.Lamp != false)
        {
            console.LightButtons(false, false, false, false);
            two.Lamp = false;
        }
    }

    public void Update()
    {
        double now = clock(), elapsed = now - previous;
        previous = now;
        // A long gap is the cabinet pause/menu. Resume with one live frame.
        if (elapsed > 250)
        {
            elapsed = StepMs;
            one.Lamp = two.Lamp = null;
        }
        accumulated += Math.Max(0, elapsed);
        while (accumulated + 1e-8 >= StepMs && State == GameOverState.None)
        {
            accumulated -= StepMs;
            Step();
        }
    }

    private void Step()
    {
        tick++;
        debris.Update();
        shake.Update();
        foreach (var wave in waves) wave.Update();
        waves.RemoveAll(w => !w.Active);

        if (phase == Phase.Ready)
        {
            if (--countdown == 0) phase = Phase.Playing;
            return;
        }
        if (phase == Phase.Result)
        {
            if (--countdown == 0)
            {
                if (round == 3 || one.Wins == 2 || two.Wins == 2)
                    State = Winner(one.Wins, two.Wins);
                else StartRound();
            }
            return;
        }

        roundTime++;
        if (solo) Think();
        if (one.Plant) Place(one);
        if (two.Plant) Place(two);
        one.Plant = two.Plant = false;
        Move(one);
        Move(two);
        ExplodeBombs();
        one.Out = Deadly(one.Cell);
        two.Out = Deadly(two.Cell);
        if (one.Out || two.Out)
        {
            FinishRound();
            return;
        }

        // On a shared square both players earn the pickup.
        var firstPrize = TakePrize(one);
        if (one.Cell == two.Cell) Award(two, firstPrize);
        else TakePrize(two);
    }

    private bool CanPlant(Player p) => !bombs.Any(b => b.Cell == p.Cell) &&
        bombs.Count(b => b.Owner == p) < p.Capacity;

    private void Place(Player p)
    {
        if (!CanPlant(p)) return;
        bombs.Add(new Bomb(p.Cell, p, p.Range, tick + Fuse));
        Sfx.PlayVaried(Sfx.Place);
    }

    private bool CanEnter(Point cell) => Grid.Contains(cell) && grid.At(cell) == Tile.Floor &&
        !bombs.Any(b => b.Cell == cell);

    private void Move(Player p)
    {
        if (tick < p.NextStep) return;
        foreach (var dir in Grid.Directions)
        {
            if ((p.Stick & dir) == 0) continue;
            var cell = Grid.Next(p.Cell, dir);
            if (!CanEnter(cell)) continue;
            p.From = p.Cell;
            p.Cell = cell;
            p.NextStep = tick + MoveDelay;
            break;
        }
    }

    private int CollapseAt(Point cell) => FirstCollapse + Grid.Edge(cell) * CollapseInterval;
    private bool Deadly(Point cell) => fireUntil[cell.X, cell.Y] > tick || roundTime >= CollapseAt(cell);

    private void ExplodeBombs()
    {
        if (!bombs.Any(b => b.GoesOff <= tick || Deadly(b.Cell))) return;
        var queue = new Queue<Bomb>(bombs.Where(b => b.GoesOff <= tick || Deadly(b.Cell)));
        var spent = new HashSet<Bomb>();
        var crates = new HashSet<Point>();
        while (queue.TryDequeue(out var bomb))
        {
            if (!spent.Add(bomb)) continue;
            foreach (var (cell, axis) in grid.Blast(bomb.Cell, bomb.Range, bombs))
            {
                if (fireUntil[cell.X, cell.Y] <= tick) fireAxis[cell.X, cell.Y] = JoystickDirection.None;
                fireAxis[cell.X, cell.Y] |= axis;
                fireUntil[cell.X, cell.Y] = tick + FireLife;
                if (cell != bomb.Cell)
                {
                    var (x, y) = Pixel(cell);
                    int dx = Math.Sign(cell.X - bomb.Cell.X), dy = Math.Sign(cell.Y - bomb.Cell.Y);
                    debris.Add(x + 3 - dy, y + 3 + dx, dx * 0.9f, dy * 0.9f - 0.2f, Gold, 9);
                    debris.Add(x + 3 + dy, y + 3 - dx, dx * 0.6f, dy * 0.6f - 0.3f, Ember, 13);
                }
                if (grid.At(cell) == Tile.Crate) crates.Add(cell);
                var hit = bombs.Find(b => b.Cell == cell);
                if (hit != null && !spent.Contains(hit)) queue.Enqueue(hit);
            }
            Pulse(bomb.Cell, Ember);
        }

        // Every blast in this wave sees the same cover, regardless of planting order.
        bombs.RemoveAll(spent.Contains);
        Sfx.Play(spent.Count > 1 ? Sfx.BigExplosion : Sfx.Explosion, 0.8f);
        if (crates.Count > 0) { repaint = true; Sfx.PlayVaried(Sfx.Break); }
        foreach (var cell in crates)
        {
            grid.Tiles[cell.X, cell.Y] = Tile.Floor;
            var (x, y) = Pixel(cell);
            debris.Shatter(x + 2, y + 2, 3, 3, Copper);
        }
        shake.Start(spent.Count > 1 ? 6 : 3, sidewaysOnly: true);
    }

    private Prize TakePrize(Player p)
    {
        var prize = grid.Prizes[p.Cell.X, p.Cell.Y];
        grid.Prizes[p.Cell.X, p.Cell.Y] = Prize.None;
        Award(p, prize);
        return prize;
    }

    private void Award(Player p, Prize prize)
    {
        if (prize == Prize.None) return;
        if (prize == Prize.Flame) p.Range = Math.Min(5, p.Range + 1);
        else p.Capacity = Math.Min(4, p.Capacity + 1);
        Sfx.Play(prize == Prize.Flame ? Sfx.PowerUp : Sfx.Pickup);
        p.LastPrize = prize;
        p.PickupUntil = tick + 26;
        Pulse(p.Cell, prize == Prize.Flame ? Gold : Mint);
    }

    private static GameOverState Winner(int first, int second) =>
        first == second ? GameOverState.Draw : first > second ? GameOverState.Player1Wins : GameOverState.Player2Wins;

    private void FinishRound()
    {
        phase = Phase.Result;
        countdown = ResultDuration;
        roundResult = Winner(one.Out ? 0 : 1, two.Out ? 0 : 1);
        if (roundResult == GameOverState.Player1Wins) one.Wins++;
        if (roundResult == GameOverState.Player2Wins) two.Wins++;
        Sfx.Play(roundResult == GameOverState.Draw ? Sfx.Hurt : Sfx.Die);
        if (one.Out) Knockout(one, Mint);
        if (two.Out) Knockout(two, Pink);
        shake.Start(6, sidewaysOnly: true);
    }

    private void Pulse(Point cell, Color color)
    {
        var (x, y) = Pixel(cell);
        waves.Add(new Ring(x + 3, y + 3, 1.3f, 8) { Color = color, AltColor = ColorFx.Dim(color, 0.45f) });
        debris.Burst(x + 2, y + 2, 2, 2, color, 6);
    }

    private void Knockout(Player p, Color color)
    {
        var (x, y) = Pixel(p.Cell);
        debris.Shatter(x + 1, y + 1, 5, 5, color);
        Pulse(p.Cell, color);
    }
}
