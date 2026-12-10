using System.Drawing;

namespace SpikeRush.Bits;

public enum ObstacleKind { Spike, Pit, Shard, Saw, Block }

public class Obstacle
{
    public ObstacleKind Kind;
    public float X, Y;          // Y: a shard's row.
    public int W = 5, H = 4;    // Spikes, pits and blocks.
    public bool Ceil;           // A spike hanging from the ceiling.
    public int Base;            // A spike's base row: its bottom row, or its top row when it hangs.
    public float Phase, Amp;    // Saws.
    public bool Tower;          // A spike tower sent by the rival in a duel.
    public int Born;
    public bool Gone, Passed;
    public float MinGap = 99;   // Closest the runner came, for near misses.
    public int Width => Kind == ObstacleKind.Saw ? 7 : W;
}

public struct RunnerState
{
    public float Cam, Y, Vy;
    public int Grav;            // 1: pulled to the floor; -1: pulled to the ceiling.
    public bool Grounded, FlipUsed;
    public int DashTicks, Ticks, Charges;
}

public struct RushInput
{
    public bool Jump, Hold, Flip, Dash;
}

public enum StepEvent { Jump, Land, Flip, Dash, Smash, Dead }

public record Zone(string Name, Color Ground, Color Edge, Color Spike);

/// <summary>
/// One runner's course and physics, in lane coordinates: x grows with distance, row 0 is the top of
/// the lane, the ceiling and floor are solid rows. The course is built ahead of the runner from short
/// pieces, from a seed, so both lanes of a duel get the same course. Runs at 60 ticks a second.
/// </summary>
public class Lane
{
    public const int RunnerX = 12, RunnerSize = 4, ZoneLength = 520, DashTicks = 28;
    private const float Gravity = 0.3f, JumpSpeed = 2.65f;

    public static readonly Zone[] Zones =
    {
        new("NEON", Color.FromArgb(59, 43, 214), Color.FromArgb(157, 140, 255), Color.FromArgb(255, 59, 107)),
        new("FLIP", Color.FromArgb(0, 137, 123), Color.FromArgb(95, 245, 223), Color.FromArgb(255, 210, 63)),
        new("SAWMILL", Color.FromArgb(194, 65, 12), Color.FromArgb(255, 160, 98), Color.FromArgb(244, 244, 244)),
        new("STEPS", Color.FromArgb(123, 44, 191), Color.FromArgb(211, 155, 255), Color.FromArgb(76, 201, 240)),
        new("OVERDRIVE", Color.FromArgb(185, 28, 28), Color.FromArgb(255, 107, 120), Color.FromArgb(255, 186, 8)),
    };

    private readonly Random random;
    private float genX = 64;

    public Lane(int height, int seed)
    {
        Height = height;
        FloorY = height - 4;
        CeilY = height > 40 ? 8 : 7;
        random = new Random(seed);
        State = new RunnerState { Y = FloorY - RunnerSize, Grav = 1, Grounded = true, Charges = 1 };
    }

    public int Height { get; }
    public int FloorY { get; }   // The floor's top row.
    public int CeilY { get; }    // The ceiling's bottom row.
    public RunnerState State;
    public List<Obstacle> Obstacles { get; } = new();

    public static float SpeedAt(int zone) => Math.Min(1.8f, 0.9f + 0.12f * zone);
    public int ZoneIndex => (int)(State.Cam / ZoneLength);
    public int Distance => (int)(State.Cam / 4);

    // ---------- The course ----------

    private float R() => (float)random.NextDouble();
    private float Mirror(float y, bool ceil) => ceil ? CeilY + FloorY - y : y;

    private void AddSpike(float x, bool ceil, int w = 5, int h = 4, int? baseRow = null) =>
        Obstacles.Add(new Obstacle { Kind = ObstacleKind.Spike, X = x, W = w, H = h, Ceil = ceil, Base = baseRow ?? (ceil ? CeilY + 1 : FloorY - 1) });

    private void AddShard(float x, float y) => Obstacles.Add(new Obstacle { Kind = ObstacleKind.Shard, X = x, Y = y });

    /// <summary>Builds the course until it reaches well past the right edge of the screen.</summary>
    public void Generate()
    {
        while (genX < State.Cam + 170)
        {
            var x = genX;
            var zone = (int)(x / ZoneLength);
            var z5 = zone % 5;
            var loop = zone >= 5;
            var tall = Height > 40;
            var kinds = new List<string> { "spike", "double", "pit", "shards" };
            if (z5 >= 1 || loop) kinds.AddRange(new[] { "carpet", "carpet", "ceil" });
            if (z5 >= 2 || loop) kinds.AddRange(new[] { "saw", "saw" });
            if (z5 >= 3 || loop) kinds.AddRange(new[] { "steps", "steps" });
            var kind = x < 120 ? "shards" : kinds[(int)(R() * kinds.Count)];
            var side = zone >= 1 && R() < 0.4f;
            float w;
            switch (kind)
            {
                case "spike":
                    AddSpike(x, side);
                    if (R() < 0.5f) AddShard(x + 2, Mirror(FloorY - 11, side));
                    w = 5;
                    break;
                case "double":
                    AddSpike(x, side);
                    AddSpike(x + 5, side);
                    w = 10;
                    break;
                case "ceil":
                    for (var i = 0; i < 3; i++) AddSpike(x + i * 5, true);
                    w = 15;
                    break;
                case "pit":
                    w = 8 + (int)(R() * 5);
                    Obstacles.Add(new Obstacle { Kind = ObstacleKind.Pit, X = x, W = (int)w });
                    AddShard(x + w / 2, FloorY - 10);
                    break;
                case "shards":
                    foreach (var (dx, dy) in new[] { (0, 6), (6, 10), (12, 6) }) AddShard(x + dx, Mirror(FloorY - dy, side));
                    w = 14;
                    break;
                case "carpet":
                    // Too long to jump: cross it on the other side.
                    var count = 4 + (int)(R() * 3);
                    var ceil = R() < 0.35f;
                    for (var i = 0; i < count; i++) AddSpike(x + i * 5, ceil);
                    AddShard(x + count * 2.5f, ceil ? FloorY - 3 : CeilY + 3);
                    w = count * 5;
                    break;
                case "saw":
                    Obstacles.Add(new Obstacle { Kind = ObstacleKind.Saw, X = x, Phase = R() * 6.28f, Amp = (FloorY - CeilY) / 2f - 5 });
                    w = 7;
                    break;
                default: // steps
                    var high = tall ? 8 : 6;
                    Obstacles.Add(new Obstacle { Kind = ObstacleKind.Block, X = x, W = 10, H = 4 });
                    Obstacles.Add(new Obstacle { Kind = ObstacleKind.Block, X = x + 10, W = 12, H = high });
                    AddSpike(x + 16, false, 5, 4, FloorY - high - 1);
                    w = 22;
                    break;
            }
            genX = x + w + MathF.Round((34 + R() * 24) * SpeedAt(zone) / 0.9f);
        }
    }

    /// <summary>Puts a spike tower in front of the runner, on the side they're running on.</summary>
    public void AddTower(int tick)
    {
        var ceil = State.Grav < 0;
        var x = State.Cam + RunnerX + 78;
        while (Obstacles.Any(o => o.Kind != ObstacleKind.Shard && Math.Abs(o.X - x) < 14) && x < State.Cam + 150) x += 4;
        Obstacles.Add(new Obstacle { Kind = ObstacleKind.Spike, X = x, W = 3, H = 7, Ceil = ceil, Base = ceil ? CeilY + 1 : FloorY - 1, Tower = true, Born = tick });
    }

    public void Prune() => Obstacles.RemoveAll(o => o.X + o.Width < State.Cam - 12);

    // ---------- Geometry ----------

    public static (float X0, float X1, float Y0, float Y1) SpikeBox(Obstacle o)
    {
        var margin = o.W > 3 ? 1 : 0;
        return o.Ceil
            ? (o.X + margin, o.X + o.W - margin, o.Base, o.Base + o.H - 1)
            : (o.X + margin, o.X + o.W - margin, o.Base - o.H + 2, o.Base + 1);
    }

    public float SawY(Obstacle o, int ticks) => (CeilY + FloorY) / 2f + MathF.Sin(ticks * 0.055f + o.Phase) * o.Amp;

    public bool InPit(float x0, float x1) => Obstacles.Any(o => o.Kind == ObstacleKind.Pit && x0 >= o.X && x1 <= o.X + o.W);

    // ---------- Physics ----------

    /// <summary>
    /// Advances one tick. With <paramref name="events"/> null it's a look-ahead: nothing on the course changes.
    /// Returns false when the runner crashes.
    /// </summary>
    public bool Step(ref RunnerState s, RushInput input, List<(StepEvent, Obstacle?)>? events)
    {
        if (input.Dash && s.Charges > 0 && s.DashTicks == 0)
        {
            s.Charges--;
            s.DashTicks = DashTicks;
            events?.Add((StepEvent.Dash, null));
        }
        if (input.Flip && (s.Grounded || !s.FlipUsed))
        {
            if (!s.Grounded) s.FlipUsed = true;
            s.Grav = -s.Grav;
            s.Vy = 0.4f * s.Grav;
            s.Grounded = false;
            events?.Add((StepEvent.Flip, null));
        }
        if (input.Jump && s.Grounded)
        {
            s.Vy = -JumpSpeed * s.Grav;
            s.Grounded = false;
            events?.Add((StepEvent.Jump, null));
        }
        if (!input.Hold && s.Vy * s.Grav < -1) s.Vy *= 0.75f; // Let go early for a hop.

        s.Cam += SpeedAt((int)(s.Cam / ZoneLength)) * (s.DashTicks > 0 ? 1.7f : 1);
        s.Ticks++;
        if (s.DashTicks > 0) s.DashTicks--;
        var previousY = s.Y;
        s.Vy = Math.Clamp(s.Vy + Gravity * s.Grav, -4, 4);
        s.Y += s.Vy;

        var x0 = s.Cam + RunnerX;
        var x1 = x0 + RunnerSize;
        var pit = InPit(x0, x1);
        s.Grounded = false;
        if (s.Grav > 0)
        {
            float surface = pit ? 999 : FloorY;
            foreach (var o in Obstacles)
            {
                if (o.Kind != ObstacleKind.Block || o.Gone || x1 <= o.X || x0 >= o.X + o.W) continue;
                var top = FloorY - o.H;
                if (previousY + RunnerSize <= top + 0.01f && top < surface) surface = top;
            }
            if (s.Y + RunnerSize >= surface)
            {
                s.Y = surface - RunnerSize;
                if (s.Vy > 2) events?.Add((StepEvent.Land, null));
                s.Vy = 0;
                s.Grounded = true;
                s.FlipUsed = false;
            }
            if (s.Y < CeilY + 1) { s.Y = CeilY + 1; s.Vy = 0; }
        }
        else
        {
            if (s.Y <= CeilY + 1)
            {
                s.Y = CeilY + 1;
                if (s.Vy < -2) events?.Add((StepEvent.Land, null));
                s.Vy = 0;
                s.Grounded = true;
                s.FlipUsed = false;
            }
            if (!pit && s.Y + RunnerSize > FloorY) { s.Y = FloorY - RunnerSize; s.Vy = 0; }
        }
        if (s.Y > Height + 2)
        {
            events?.Add((StepEvent.Dead, null));
            return false;
        }

        var y0 = s.Y;
        var y1 = s.Y + RunnerSize;
        foreach (var o in Obstacles)
        {
            if (o.Gone || o.Kind is ObstacleKind.Shard or ObstacleKind.Pit || o.X > x1 + 1 || o.X + o.Width < x0 - 1) continue;
            bool hit;
            if (o.Kind == ObstacleKind.Spike)
            {
                var b = SpikeBox(o);
                hit = x1 > b.X0 && x0 < b.X1 && y1 > b.Y0 && y0 < b.Y1;
            }
            else if (o.Kind == ObstacleKind.Block)
            {
                var top = FloorY - o.H;
                hit = x1 > o.X && x0 < o.X + o.W && y1 > top + 0.5f && y0 < FloorY;
            }
            else
            {
                var cy = SawY(o, s.Ticks);
                var cx = o.X + 3;
                var nx = Math.Clamp(cx, x0, x1);
                var ny = Math.Clamp(cy, y0, y1);
                hit = (nx - cx) * (nx - cx) + (ny - cy) * (ny - cy) < 9;
            }
            if (!hit) continue;
            if (s.DashTicks > 0)
            {
                if (events == null) continue;
                o.Gone = true;
                events.Add((StepEvent.Smash, o));
            }
            else
            {
                events?.Add((StepEvent.Dead, null));
                return false;
            }
        }
        return true;
    }

    /// <summary>Whether the runner survives <paramref name="ticks"/> ticks after this input, doing nothing more.</summary>
    public bool Survives(RushInput first, int ticks)
    {
        var s = State;
        var input = first;
        input.Hold = true;
        for (var i = 0; i < ticks; i++)
        {
            if (!Step(ref s, input, null)) return false;
            input = new RushInput { Hold = true };
        }
        return true;
    }
}
