namespace Blindside;

/// <summary>
/// Light left on the maze by every light source except the viewer's own flashlight (which the
/// renderer works out exactly, as a round spotlight from the eye). Sources cast rays through the
/// maze; each ray brightens the floor cells it crosses (four per tile each way) and the wall face
/// it stops on (four strips per face). Layer 0 holds player 1's lights, layer 1 player 2's, layer 2
/// everything shared: flares, decoys, pads. Player 1's view reads layers 1 and 2, and so on.
/// </summary>
internal sealed class Lighting
{
    public const int Res = 4, Cells = Maze.Size * Res, Bins = 4;
    public const int Shared = 2;
    private const double StepLength = 0.08;

    private readonly float[][] floor = { new float[Cells * Cells], new float[Cells * Cells], new float[Cells * Cells] };
    private readonly float[][] walls = { new float[WallSlots], new float[WallSlots], new float[WallSlots] };
    private const int WallSlots = Maze.Size * Maze.Size * 4 * Bins;
    private readonly Maze maze;

    public Lighting(Maze maze) => this.maze = maze;

    public void Clear()
    {
        foreach (var f in floor) Array.Clear(f);
        foreach (var w in walls) Array.Clear(w);
    }

    /// <summary>A flashlight: bright in the middle of its beam, fading to nothing at the edge.</summary>
    public void Cone(int layer, double x, double y, double angle, double range, double power)
    {
        const int rays = 56;
        const double half = Torch.Edge;
        for (int i = 0; i < rays; i++)
        {
            double off = -half + 2 * half * (i + 0.5) / rays;
            Ray(layer, x, y, angle + off, range, power * Torch.Cone(Math.Abs(off)));
        }
    }

    /// <summary>A light shining all round, like a flare or a muzzle flash.</summary>
    public void Omni(int layer, double x, double y, double range, double power)
    {
        int rays = (int)(range * 32);
        for (int i = 0; i < rays; i++) Ray(layer, x, y, 2 * Math.PI * i / rays, range, power);
    }

    private void Ray(int layer, double x, double y, double angle, double range, double power)
    {
        if (power <= 0) return;
        double dx = Math.Cos(angle) * StepLength, dy = Math.Sin(angle) * StepLength;
        int tx = (int)Math.Floor(x), ty = (int)Math.Floor(y);
        var f = floor[layer];
        for (double t = 0; t < range; t += StepLength)
        {
            double nx = x + dx, ny = y + dy;
            int ntx = (int)Math.Floor(nx), nty = (int)Math.Floor(ny);
            double light = power * Torch.Falloff(t, range);
            if (maze[ntx, nty] != 0)
            {
                // Which face of the wall tile did the ray come through, and how far along it?
                int face;
                double along;
                if (ntx != tx)
                {
                    face = dx > 0 ? 0 : 1;
                    along = ny - Math.Floor(ny);
                }
                else
                {
                    face = dy > 0 ? 2 : 3;
                    along = nx - Math.Floor(nx);
                }
                int slot = WallSlot(ntx, nty, face, (int)(along * Bins));
                if (slot >= 0) walls[layer][slot] = Math.Max(walls[layer][slot], (float)light);
                return;
            }
            x = nx;
            y = ny;
            tx = ntx;
            ty = nty;
            int cx = (int)(x * Res), cy = (int)(y * Res);
            if (cx >= 0 && cy >= 0 && cx < Cells && cy < Cells)
                f[cy * Cells + cx] = Math.Max(f[cy * Cells + cx], (float)light);
        }
    }

    /// <summary>Face 0 is a wall's west side, 1 east, 2 north, 3 south.</summary>
    public static int WallSlot(int x, int y, int face, int bin)
    {
        if (x < 0 || y < 0 || x >= Maze.Size || y >= Maze.Size) return -1;
        return ((y * Maze.Size + x) * 4 + face) * Bins + Math.Clamp(bin, 0, Bins - 1);
    }

    public float Wall(int layer, int slot) => slot < 0 ? 0 : walls[layer][slot];

    /// <summary>Floor light at a point, blended between the four nearest cells.</summary>
    public double Floor(int layer, double x, double y)
    {
        double gx = x * Res - 0.5, gy = y * Res - 0.5;
        int x0 = (int)Math.Floor(gx), y0 = (int)Math.Floor(gy);
        double fx = gx - x0, fy = gy - y0;
        var f = floor[layer];
        double At(int cx, int cy) => cx < 0 || cy < 0 || cx >= Cells || cy >= Cells ? 0 : f[cy * Cells + cx];
        return (At(x0, y0) * (1 - fx) + At(x0 + 1, y0) * fx) * (1 - fy) + (At(x0, y0 + 1) * (1 - fx) + At(x0 + 1, y0 + 1) * fx) * fy;
    }
}

/// <summary>The shape of a flashlight beam, shared by the light map and the renderer.</summary>
internal static class Torch
{
    public const double Range = 6.5;
    public const double Core = 0.30, Edge = 0.55; // radians off the beam's middle

    public static double Cone(double off) =>
        off <= Core ? (off < 0.12 ? 1.15 : 1) : off >= Edge ? 0 : (Edge - off) / (Edge - Core);

    public static double Falloff(double distance, double range) =>
        distance >= range ? 0 : Math.Pow(1 - distance / range, 1.2);
}
