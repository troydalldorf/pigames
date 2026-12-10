using System.Drawing;
using BomberMan.Bits;
using Core;

namespace BomberMan;

public sealed partial class BombermanGame
{
    private int thinkAt;
    private readonly record struct Route(Point Cell, JoystickDirection First, int Steps);

    private void Think()
    {
        if (tick < thinkAt) return;
        thinkAt = tick + MoveDelay;
        two.Stick = JoystickDirection.None;
        var dangers = Forecast(bombs);
        var reachable = Routes(dangers);

        if (dangers[two.Cell.X, two.Cell.Y] <= tick + Fuse)
        {
            // Take the shortest exit before considering another attack.
            var escape = reachable.Find(r => dangers[r.Cell.X, r.Cell.Y] > tick + Fuse);
            two.Stick = escape.First;
            return;
        }

        if (CanPlant(two) && TargetValue(two.Cell) > 0)
        {
            var proposed = new List<Bomb>(bombs) { new(two.Cell, two, two.Range, tick + Fuse) };
            var afterPlant = Forecast(proposed);
            var exit = Routes(afterPlant).Find(r => afterPlant[r.Cell.X, r.Cell.Y] > tick + Fuse);
            if (exit.First != JoystickDirection.None)
            {
                two.Plant = true;
                two.Stick = exit.First;
                return;
            }
        }

        var best = double.NegativeInfinity;
        foreach (var route in reachable)
        {
            var cell = route.Cell;
            if (dangers[cell.X, cell.Y] <= tick + Fuse) continue;
            var distance = Math.Abs(cell.X - one.Cell.X) + Math.Abs(cell.Y - one.Cell.Y);
            var score = TargetValue(cell) - route.Steps * 1.6 - distance * 0.9;
            if (grid.Prizes[cell.X, cell.Y] != Prize.None) score += 12;
            score += random.NextDouble() * 0.5;
            if (score <= best) continue;
            best = score;
            two.Stick = route.First;
        }
    }

    private int TargetValue(Point origin)
    {
        var value = 0;
        foreach (var (cell, _) in grid.Blast(origin, two.Range, bombs))
        {
            if (cell == one.Cell) value += 16;
            if (grid.At(cell) == Tile.Crate) value += 5;
        }
        return value;
    }

    private int[,] Forecast(List<Bomb> layout)
    {
        var danger = new int[Grid.Width, Grid.Height];
        for (var y = 0; y < Grid.Height; y++)
        for (var x = 0; x < Grid.Width; x++)
            danger[x, y] = fireUntil[x, y] > tick ? tick : tick + CollapseAt(new Point(x, y)) - roundTime;

        // Follow early detonations through the same blocking tiles as the real flames.
        var pending = new PriorityQueue<Bomb, int>();
        foreach (var b in layout)
            pending.Enqueue(b, Math.Min(b.GoesOff, danger[b.Cell.X, b.Cell.Y]));
        var visited = new HashSet<Bomb>();
        while (pending.TryDequeue(out var bomb, out var when))
        {
            if (!visited.Add(bomb)) continue;
            foreach (var (cell, _) in grid.Blast(bomb.Cell, bomb.Range, layout))
            {
                danger[cell.X, cell.Y] = Math.Min(danger[cell.X, cell.Y], when);
                var hit = layout.Find(b => b.Cell == cell);
                if (hit != null && !visited.Contains(hit)) pending.Enqueue(hit, when);
            }
        }
        return danger;
    }

    private List<Route> Routes(int[,] danger)
    {
        // Breadth-first order also gives the earliest arrival time at each square.
        var routes = new List<Route> { new(two.Cell, JoystickDirection.None, 0) };
        var seen = new bool[Grid.Width, Grid.Height];
        seen[two.Cell.X, two.Cell.Y] = true;
        for (var i = 0; i < routes.Count; i++)
        {
            var route = routes[i];
            foreach (var dir in Grid.Directions)
            {
                var cell = Grid.Next(route.Cell, dir);
                if (!CanEnter(cell) || seen[cell.X, cell.Y]) continue;
                int steps = route.Steps + 1;
                if (danger[cell.X, cell.Y] <= tick + steps * MoveDelay) continue;
                seen[cell.X, cell.Y] = true;
                routes.Add(new Route(cell, route.Steps == 0 ? dir : route.First, steps));
            }
        }
        return routes;
    }
}
