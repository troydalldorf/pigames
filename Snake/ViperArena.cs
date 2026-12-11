using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Sounds;

namespace Snake;

internal sealed partial class ViperArena
{
    internal const int Columns = 20, Rows = 16;
    private const int PlayingCores = 3, FrenzyCores = 9, WinsNeeded = 3;
    private const int ChainWindow = 90, FrenzyDuration = 150, ImpactDuration = 38;
    private const double StepMs = 1000.0 / 30;
    private static readonly Color Mint = Color.FromArgb(69, 255, 168);
    private static readonly Color Pink = Color.FromArgb(255, 76, 158);
    private static readonly Color Gold = Color.FromArgb(255, 190, 50);
    private static readonly Color Ice = Color.FromArgb(210, 251, 255);

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Random random = new();
    private readonly List<Point> cores = new(FrenzyCores);
    private readonly Viper[] snakes;
    private readonly List<Ring> waves = new();
    private readonly Particles sparks = new(0.025f, 140);
    private readonly bool duel;
    private double lastMs, remainder;
    private int tick, ready, impact, chain, chainTime, frenzy, bites, round;
    private Point arcOrigin;
    private int arcTicks;
    private GameOverState result;
    internal IReadOnlyList<Viper> Snakes => snakes;
    internal IReadOnlyList<Point> Cores => cores;
    internal int Score { get; private set; }
    internal GameOverState State { get; private set; }

    internal ViperArena(bool duel)
    {
        this.duel = duel;
        var first = new Viper(Mint, Color.FromArgb(8, 111, 118));
        snakes = duel ? new[] { first, new Viper(Pink, Color.FromArgb(135, 36, 122)) } : new[] { first };
        NewRound();
    }

    internal static int PixelX(int column) => 3 + 3 * column;
    internal static int PixelY(int row) => 9 + 3 * row;

    private void NewRound()
    {
        round++;
        ready = round == 1 ? 54 : 25;
        snakes[0].Reset(new Point(5, 11), 1);
        if (duel) snakes[1].Reset(new Point(14, 4), -1);
        cores.Clear();
        cores.Add(new Point(9, 11));
        cores.Add(new Point(10, 4));
        if (!duel) cores.Add(new Point(14, 8));
        waves.Clear();
        sparks.Clear();
    }

    internal void Read(int seat, IPlayerConsole console) =>
        snakes[seat].Read(console, ready <= 15 && impact == 0, ready == 0 && impact == 0);

    internal void Update()
    {
        var now = clock.Elapsed.TotalMilliseconds;
        var elapsed = now - lastMs;
        lastMs = now;
        // A cabinet pause or a long stall must not send the snakes racing ahead on resume.
        remainder += elapsed > 250 ? StepMs : elapsed;
        while (remainder >= StepMs)
        {
            Step();
            remainder -= StepMs;
        }
    }

    internal void Step()
    {
        if (State != GameOverState.None) return;
        tick++;
        if (arcTicks > 0) arcTicks--;
        sparks.Update();
        for (var i = waves.Count - 1; i >= 0; i--)
        {
            waves[i].Update();
            if (!waves[i].Active) waves.RemoveAt(i);
        }
        if (impact > 0)
        {
            AdvanceImpact();
            return;
        }
        if (ready > 0)
        {
            ready--;
            return;
        }

        if (chainTime > 0 && --chainTime == 0) chain = 0;
        if (frenzy > 0 && --frenzy == 0 && cores.Count > PlayingCores)
            cores.RemoveRange(PlayingCores, cores.Count - PlayingCores);

        // Plan both moves against the same board, including which tails will actually vacate.
        Span<Point> targets = stackalloc Point[snakes.Length];
        Span<bool> moves = stackalloc bool[snakes.Length];
        Span<bool> eats = stackalloc bool[snakes.Length];
        for (var i = 0; i < snakes.Length; i++)
        {
            var s = snakes[i];
            var speed = duel ? 4 : Math.Min(6, 4 + bites / 8);
            if (frenzy > 0) speed = Math.Max(5, speed);
            s.Travel += s.Boost > 0 ? 8 : speed;
            if (s.Recharge > 0) s.Recharge--;
            if (s.Boost > 0) s.Boost--;
            moves[i] = s.Travel >= 12;
            if (moves[i]) s.Travel -= 12;
            targets[i] = moves[i] ? s.Aim() : s.Head;
            eats[i] = moves[i] && cores.Contains(targets[i]);
        }

        bool collision = false;
        for (var i = 0; i < snakes.Length; i++)
        {
            if (!moves[i]) continue;
            var p = targets[i];
            bool hit = p.X < 0 || p.Y < 0 || p.X >= Columns || p.Y >= Rows;
            for (var j = 0; j < snakes.Length; j++)
            {
                var body = snakes[j].Body;
                var solid = body.Count - (moves[j] && !eats[j] ? 1 : 0);
                hit |= body.IndexOf(p, 0, solid) >= 0;
                if (j != i && moves[j] && targets[j] == p) hit = true;
            }
            snakes[i].Crashed = hit;
            collision |= hit;
        }
        bool collected = false;
        for (var i = 0; i < snakes.Length; i++)
        {
            if (!moves[i] || snakes[i].Crashed) continue;
            var snake = snakes[i];
            if (snake.Boost > 0)
            {
                var tail = snake.Body[^1];
                sparks.Burst(PixelX(tail.X), PixelY(tail.Y), 1, 1, snake.Ink, 2, -snake.Heading.Width);
            }
            snake.Move(targets[i], eats[i]);
            if (eats[i])
            {
                Bite(snake);
                collected = true;
            }
        }
        if (collision)
        {
            StartImpact();
            return;
        }

        if (!collected) return;
        Refill(duel ? 2 : frenzy > 0 ? FrenzyCores : PlayingCores);
        if (cores.Count == 0) // Every cell is occupied.
        {
            if (duel)
            {
                snakes[0].Crashed = snakes[0].Body.Count <= snakes[1].Body.Count;
                snakes[1].Crashed = snakes[1].Body.Count <= snakes[0].Body.Count;
            }
            StartImpact();
        }
    }

    private void Bite(Viper snake)
    {
        var head = snake.Head;
        cores.Remove(head);
        var hot = frenzy > 0;
        if (!duel)
        {
            bites++;
            chain = hot ? 0 : Math.Min(3, chain + 1);
            Score += hot ? 100 : 10 * chain;
            if (chain == 3)
            {
                frenzy = FrenzyDuration;
                chain = 0;
            }
            chainTime = chain > 0 ? ChainWindow : 0;
        }
        if (frenzy > 0)
        {
            arcOrigin = head;
            arcTicks = 10;
        }
        Pulse(head, frenzy > 0 ? Gold : snake.Ink, frenzy == FrenzyDuration ? 30 : 8);
        if (frenzy == FrenzyDuration) Sfx.Play(Sfx.PowerUp);
        else if (!duel && chain > 0) Sfx.Play(Sfx.Combo, pitch: 0.9f + 0.15f * chain);
        else Sfx.PlayVaried(Sfx.Pickup);
    }

    private void Refill(int count)
    {
        while (cores.Count < count)
        {
            // A random start and a bounded scan also work when only one cell is free.
            int start = random.Next(Columns * Rows);
            bool placed = false;
            for (var i = 0; i < Columns * Rows; i++)
            {
                var cell = (start + i) % (Columns * Rows);
                var p = new Point(cell % Columns, cell / Columns);
                if (cores.Contains(p) || snakes.Any(s => s.Body.Contains(p))) continue;
                cores.Add(p);
                placed = true;
                break;
            }
            if (!placed) break;
        }
    }

    private void Pulse(Point cell, Color ink, int radius)
    {
        int x = PixelX(cell.X), y = PixelY(cell.Y);
        waves.Add(new Ring(x, y, 1.5f, radius) { Color = ColorFx.Dim(ink, 0.53f), AltColor = ColorFx.Dim(ink, 0.25f) });
        for (var i = 0; i < 12; i++)
        {
            var angle = i * MathF.Tau / 12;
            var speed = i % 2 == 0 ? 1.4f : 0.85f;
            sparks.Add(x, y, MathF.Cos(angle) * speed, MathF.Sin(angle) * speed, i % 3 == 0 ? Ice : ink, 12 + i % 4);
        }
    }

    private void StartImpact()
    {
        impact = ImpactDuration;
        Sfx.Play(Sfx.Crash);
        foreach (var s in snakes)
            if (s.Crashed) Pulse(s.Head, s.Ink, 22);
        if (!duel)
        {
            result = GameOverState.ScoreComplete;
            return;
        }
        // A double knockout gives both seats a point, including a draw at match point.
        if (snakes[1].Crashed) snakes[0].Wins++;
        if (snakes[0].Crashed) snakes[1].Wins++;
        bool p1 = snakes[0].Wins >= WinsNeeded, p2 = snakes[1].Wins >= WinsNeeded;
        result = p1 && p2 ? GameOverState.Draw : p1 ? GameOverState.Player1Wins :
            p2 ? GameOverState.Player2Wins : GameOverState.None;
    }

    private static int BurntSegments(Viper s, int age) => Math.Min(s.Body.Count, (age * s.Body.Count + 23) / 24);

    private void AdvanceImpact()
    {
        var age = ImpactDuration - impact;
        foreach (var s in snakes)
        {
            if (!s.Crashed) continue;
            for (var i = BurntSegments(s, age); i < BurntSegments(s, age + 1); i++)
            {
                var p = s.Body[i];
                sparks.Shatter(PixelX(p.X) - 1, PixelY(p.Y) - 1, 3, 3, s.Ink, s.Heading.Width);
            }
        }
        if (--impact > 0) return;
        if (result != GameOverState.None) State = result;
        else NewRound();
    }
}
