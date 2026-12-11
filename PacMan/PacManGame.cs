using System.Drawing;
using Core;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace PacMan;

public sealed partial class PacManGame : IDuoPlayableGameElement, IHighScoreGame
{
    private static readonly Point[] Starts = { new(7, 9), new(7, 3) };
    private static readonly Point Nest = new(7, 6);
    private static readonly Point[] Corners = { new(1, 1), new(13, 11), new(13, 1) };
    internal readonly Mover[] Players = { new(Starts[0]), new(Starts[1]) };
    internal readonly Mover[] Ghosts = { new(Nest), new(Nest), new(Nest) };
    internal readonly char[,] Food = new char[Maze.Width, Maze.Height];
    internal int Remaining { get; private set; }
    internal int Power { get; private set; }
    internal int Lives { get; private set; } = 3;
    internal int Round { get; private set; }
    private int tick, ready, combo, hitFlash, nextWaka;
    private bool wakaFlip;
    public int FinalScore { get; private set; }
    public string HighScoreKey => "pac-man-2p";
    public string HighScoreTitle => "PAC-MAN 2P";
    public GameOverState State { get; private set; }

    public PacManGame() => LoadRound();

    private void LoadRound()
    {
        Round++;
        Remaining = 0;
        for (var y = 0; y < Maze.Height; y++)
        for (var x = 0; x < Maze.Width; x++)
        {
            Food[x, y] = Maze.Rows[y][x];
            if (Food[x, y] is '.' or 'o') Remaining++;
        }
        ResetActors();
    }

    private void ResetActors()
    {
        for (var i = 0; i < Players.Length; i++) Players[i].Reset(Starts[i]);
        for (var i = 0; i < Ghosts.Length; i++)
        {
            Ghosts[i].Reset(Nest);
            Ghosts[i].Rest = 15 + 28 * i;
        }
        tick = Power = combo = 0;
        ready = 42;
    }

    public void HandleInput(IPlayerConsole console) => Steer(Players[0], console.ReadJoystick());
    public void Handle2PInput(IPlayerConsole console) =>
        Steer(Players[1], new PlayerConsoleInversionDecorator(console).ReadJoystick());

    private static void Steer(Mover player, JoystickDirection stick)
    {
        var horizontal = stick.IsRight() ? 1 : stick.IsLeft() ? -1 : 0;
        var vertical = stick.IsDown() ? 1 : stick.IsUp() ? -1 : 0;
        // On a diagonal, buffer the turn across the current corridor.
        if (vertical != 0 && (horizontal == 0 || player.Heading.Height == 0))
            player.Wanted = new Size(0, vertical);
        else if (horizontal != 0) player.Wanted = new Size(horizontal, 0);
    }

    public void Update()
    {
        if (State != GameOverState.None) return;
        if (hitFlash > 0)
        {
            if (--hitFlash == 0)
            {
                if (Lives == 0) State = GameOverState.ScoreComplete;
                else ResetActors();
            }
            return;
        }
        if (ready > 0) { ready--; return; }

        tick++;
        if (Power > 0) Power--;
        foreach (var player in Players)
        {
            if (tick % 4 != 0) player.Walk();
            if (player.Progress == 0) Collect(player.Cell);
        }
        if (Remaining == 0) { Sfx.Play(Sfx.LevelUp); LoadRound(); return; }
        if (Power == 20) Sfx.Play(Sfx.Alarm, 0.7f);

        for (var i = 0; i < Ghosts.Length; i++)
        {
            var ghost = Ghosts[i];
            if (ghost.Rest > 0) { ghost.Rest--; continue; }
            bool advance = Power > 0 ? tick % 3 == 0 : tick % 2 == 0 || Round > 1 && tick % 8 == 1;
            if (advance)
            {
                if (ghost.Progress == 0) ChooseTurn(ghost, i);
                ghost.Walk();
            }
            if (!Players.Any(player => Touching(player.Pixel, ghost.Pixel))) continue;
            if (Power > 0)
            {
                Sfx.Play(PacManSounds.Gobble, 1, 1 + 0.15f * Math.Min(combo, 3));
                FinalScore += 200 << Math.Min(combo++, 3);
                ghost.Reset(Nest);
                ghost.Rest = 60;
            }
            else
            {
                Lives--;
                Sfx.Play(Sfx.Die);
                hitFlash = 25;
                return;
            }
        }
    }

    private void Collect(Point p)
    {
        char pellet = Food[p.X, p.Y];
        if (pellet != '.' && pellet != 'o') return;
        Food[p.X, p.Y] = ' ';
        Remaining--;
        FinalScore += pellet == 'o' ? 50 : 10;
        if (pellet == 'o') Sfx.Play(Sfx.PowerUp);
        else if (tick >= nextWaka)
        {
            nextWaka = tick + 4;
            Sfx.Play((wakaFlip = !wakaFlip) ? PacManSounds.WakaUp : PacManSounds.WakaDown, 0.7f);
        }
        if (pellet == 'o') { Power = Math.Max(100, 210 - 15 * (Round - 1)); combo = 0; }
    }

    private void ChooseTurn(Mover ghost, int index)
    {
        Point target = Players[index % 2].Cell;
        bool scatter = tick % 540 > 435;
        if (scatter && Power == 0) target = Corners[index];
        var distance = Maze.Distances(target);
        // Each ghost has a different tie-break order at intersections.
        Size reverse = new(-ghost.Heading.Width, -ghost.Heading.Height);
        Size best = reverse;
        int bestCost = int.MaxValue;
        for (var n = 0; n < 4; n++)
        {
            Size step = Maze.Steps[(index + n) % 4];
            var next = Maze.Next(ghost.Cell, step);
            if (step == reverse || !Maze.Open(next)) continue;
            int cost = distance[next.X, next.Y] * (Power > 0 ? -1 : 1);
            if (cost < bestCost) { bestCost = cost; best = step; }
        }
        ghost.Wanted = best;
    }

    private static bool Touching(Point a, Point b)
    {
        var dx = Math.Abs(a.X - b.X);
        if (a.Y == Maze.TunnelRow * Maze.Tile && b.Y == a.Y) dx = Math.Min(dx, Maze.Width * Maze.Tile - dx);
        return dx + Math.Abs(a.Y - b.Y) <= 2;
    }
}
