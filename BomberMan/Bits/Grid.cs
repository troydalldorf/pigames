using System.Drawing;
using Core;

namespace BomberMan.Bits;

internal enum Tile { Floor, Pillar, Crate }
internal enum Prize { None, Flame, Bomb }

internal sealed class Grid
{
    public const int Width = 9, Height = 7;
    public static readonly JoystickDirection[] Directions =
        { JoystickDirection.Up, JoystickDirection.Right, JoystickDirection.Down, JoystickDirection.Left };

    public readonly Tile[,] Tiles = new Tile[Width, Height];
    public readonly Prize[,] Prizes = new Prize[Width, Height];

    public Grid(Random random)
    {
        // Build half a yard, then rotate it so both seats get the same openings and loot.
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            int mx = Width - 1 - x, my = Height - 1 - y;
            if (y * Width + x > my * Width + mx) continue;
            var tile = Tile.Floor;
            var prize = Prize.None;
            if (x % 2 == 1 && y % 2 == 1) tile = Tile.Pillar;
            else if (random.Next(100) < 56)
            {
                tile = Tile.Crate;
                prize = random.Next(5) switch { 0 => Prize.Flame, 1 => Prize.Bomb, _ => Prize.None };
            }
            Tiles[x, y] = Tiles[mx, my] = tile;
            Prizes[x, y] = Prizes[mx, my] = prize;
        }

        SetPair(0, 6, Tile.Floor);
        SetPair(1, 6, Tile.Floor);
        SetPair(2, 6, Tile.Floor);
        SetPair(2, 5, Tile.Floor); // Turn here to escape the first blast.
        SetPair(0, 5, Tile.Floor);
        SetPair(0, 4, Tile.Crate, Prize.Flame);
        SetPair(3, 6, Tile.Crate, Prize.Bomb);
        SetPair(4, 3, Tile.Floor);
    }

    private void SetPair(int x, int y, Tile tile, Prize prize = Prize.None)
    {
        Tiles[x, y] = Tiles[Width - 1 - x, Height - 1 - y] = tile;
        Prizes[x, y] = Prizes[Width - 1 - x, Height - 1 - y] = prize;
    }

    public static Point Next(Point p, JoystickDirection dir) => dir switch
    {
        JoystickDirection.Up => new(p.X, p.Y - 1),
        JoystickDirection.Down => new(p.X, p.Y + 1),
        JoystickDirection.Left => new(p.X - 1, p.Y),
        JoystickDirection.Right => new(p.X + 1, p.Y),
        _ => p
    };

    public static bool Contains(Point p) => (uint)p.X < Width && (uint)p.Y < Height;
    public Tile At(Point p) => Tiles[p.X, p.Y];
    public static int Edge(Point p) => Math.Min(Math.Min(p.X, Width - 1 - p.X), Math.Min(p.Y, Height - 1 - p.Y));

    // Blast resolution and the CPU use the same ray rules, including the first crate or bomb.
    public IEnumerable<(Point Cell, JoystickDirection Axis)> Blast(Point origin, int range, List<Bomb> bombs)
    {
        yield return (origin, JoystickDirection.Up | JoystickDirection.Right);
        foreach (var dir in Directions)
        {
            var cell = origin;
            for (var i = 0; i < range; i++)
            {
                cell = Next(cell, dir);
                if (!Contains(cell) || At(cell) == Tile.Pillar) break;
                yield return (cell, dir);
                if (At(cell) == Tile.Crate || bombs.Any(b => b.Cell == cell)) break;
            }
        }
    }
}
