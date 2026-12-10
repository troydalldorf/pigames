using System.Drawing;

namespace PacMan;

internal static class Maze
{
    internal static readonly string[] Rows =
    {
        "###############",
        "#o....#.#....o#",
        "#.###.#.#.###.#",
        "#...... ......#",
        "#.##.#.#.#.##.#",
        "#....#...#....#",
        "...#.## ##.#...",
        "#....#...#....#",
        "#.##.#.#.#.##.#",
        "#...... ......#",
        "#.###.#.#.###.#",
        "#o....#.#....o#",
        "###############"
    };

    internal const int Width = 15, Height = 13, Tile = 4, TunnelRow = 6;
    internal static readonly Size[] Steps = { new(1, 0), new(0, 1), new(-1, 0), new(0, -1) };
    internal static bool Open(Point p) => p.X >= 0 && p.X < Width && p.Y >= 0 && p.Y < Height && Rows[p.Y][p.X] != '#';

    internal static Point Next(Point from, Size step)
    {
        var p = from + step;
        if (p.Y == TunnelRow) p.X = (p.X + Width) % Width;
        return p;
    }

    // Distances follow corridors and the wrap tunnel, including when ghosts flee.
    internal static int[,] Distances(Point target)
    {
        var distance = new int[Width, Height];
        var queue = new Queue<Point>();
        queue.Enqueue(target);
        distance[target.X, target.Y] = 1;
        while (queue.TryDequeue(out var current))
        {
            foreach (var step in Steps)
            {
                var next = Next(current, step);
                if (!Open(next) || distance[next.X, next.Y] != 0) continue;
                distance[next.X, next.Y] = distance[current.X, current.Y] + 1;
                queue.Enqueue(next);
            }
        }
        return distance;
    }
}

internal sealed class Mover
{
    internal Point Cell;
    internal Size Heading;
    internal Size Wanted;
    internal int Progress;
    internal int Rest;

    internal Mover(Point spawn) => Reset(spawn);

    internal void Reset(Point spawn)
    {
        Cell = spawn;
        Heading = Wanted = Size.Empty;
        Progress = 0;
        Rest = 0;
    }

    internal Point Pixel => new((Cell.X * Maze.Tile + Progress * Heading.Width + Maze.Width * Maze.Tile)
        % (Maze.Width * Maze.Tile), Cell.Y * Maze.Tile + Progress * Heading.Height);

    internal void Walk()
    {
        if (Progress == 0)
        {
            if (Wanted != Size.Empty && Maze.Open(Maze.Next(Cell, Wanted))) Heading = Wanted;
            if (Heading == Size.Empty || !Maze.Open(Maze.Next(Cell, Heading))) return;
        }
        else if (Wanted != Size.Empty && Wanted.Width == -Heading.Width && Wanted.Height == -Heading.Height)
        {
            Cell = Maze.Next(Cell, Heading);
            Heading = Wanted;
            Progress = Maze.Tile - Progress;
        }

        if (++Progress < Maze.Tile) return;
        Cell = Maze.Next(Cell, Heading);
        Progress = 0;
    }
}
