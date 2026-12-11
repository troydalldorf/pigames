namespace Tidecoil.Bits;

/// <summary>
/// A channel the pearls follow, from where they enter (s = 0, usually off the screen or at the duel's
/// spout) to the Maw (s = <see cref="Length"/>). Built from lines, arcs and spirals in screen pixels
/// (a pixel's centre is at +0.5), then resampled every <see cref="Step"/> pixels so a distance along
/// the channel turns into a point with one lookup.
/// </summary>
public sealed class Track
{
    public const float Step = 0.5f;

    private readonly (float X, float Y)[] points;
    private readonly Dictionary<int, List<(float S, float Y)>> crossings = new();

    private Track((float X, float Y)[] points)
    {
        this.points = points;
        Length = (points.Length - 1) * Step;
        // Where the channel passes over each column, for spotting shots threaded through a gap.
        var lastColumn = int.MinValue;
        for (var i = 0; i < points.Length; i++)
        {
            var column = (int)MathF.Floor(points[i].X);
            if (column == lastColumn || column is < 0 or > 63) { lastColumn = column; continue; }
            lastColumn = column;
            if (!crossings.TryGetValue(column, out var list)) crossings[column] = list = new List<(float S, float Y)>();
            if (list.All(c => Math.Abs(c.Y - points[i].Y) > 2)) list.Add((i * Step, points[i].Y));
        }
    }

    public float Length { get; }
    public IReadOnlyList<(float X, float Y)> Points => points;
    public (float X, float Y) End => points[^1];

    /// <summary>The point <paramref name="s"/> pixels along the channel, held at either end.</summary>
    public (float X, float Y) At(float s)
    {
        if (s <= 0) return points[0];
        if (s >= Length) return points[^1];
        var f = s / Step;
        var i = (int)f;
        var t = f - i;
        var a = points[i];
        var b = points[i + 1];
        return (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
    }

    /// <summary>The places the channel crosses a column: how far along, and at what height.</summary>
    public IReadOnlyList<(float S, float Y)> CrossingsAt(int column) =>
        crossings.TryGetValue(column, out var list) ? list : Array.Empty<(float S, float Y)>();

    /// <summary>The same channel turned half a turn about the screen's centre, for player 2's side.</summary>
    public Track Turned() => new(points.Select(p => (64 - p.X, 64 - p.Y)).ToArray());

    // ---------- Building ----------

    public sealed class Builder
    {
        private readonly List<(float X, float Y)> raw = new();
        private float x, y;

        public Builder(float x, float y)
        {
            this.x = x;
            this.y = y;
            raw.Add((x, y));
        }

        public Builder Line(float toX, float toY)
        {
            var n = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt((toX - x) * (toX - x) + (toY - y) * (toY - y)) / 0.2f));
            for (var i = 1; i <= n; i++) raw.Add((x + (toX - x) * i / n, y + (toY - y) * i / n));
            x = toX;
            y = toY;
            return this;
        }

        /// <summary>An arc round (cx, cy) from angle a0 to a1 in degrees; 0 is right, 90 is down.</summary>
        public Builder Arc(float cx, float cy, float r, float a0, float a1) => Spiral(cx, cy, r, r, a0, a1);

        /// <summary>A spiral round (cx, cy), its radius going from r0 to r1 while the angle goes from a0 to a1.</summary>
        public Builder Spiral(float cx, float cy, float r0, float r1, float a0, float a1)
        {
            var n = Math.Max(4, (int)MathF.Ceiling(Math.Abs(a1 - a0) * MathF.PI / 180 * Math.Max(r0, r1) / 0.2f));
            for (var i = 1; i <= n; i++)
            {
                var t = (float)i / n;
                var a = (a0 + (a1 - a0) * t) * MathF.PI / 180;
                var r = r0 + (r1 - r0) * t;
                raw.Add((cx + r * MathF.Cos(a), cy + r * MathF.Sin(a)));
            }
            (x, y) = raw[^1];
            return this;
        }

        public Track Build()
        {
            var pts = new List<(float X, float Y)> { raw[0] };
            var acc = 0f;
            for (var i = 1; i < raw.Count; i++)
            {
                var (ax, ay) = raw[i - 1];
                var (bx, by) = raw[i];
                var seg = MathF.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                while (acc + seg >= Step && seg > 0)
                {
                    var t = (Step - acc) / seg;
                    ax += (bx - ax) * t;
                    ay += (by - ay) * t;
                    pts.Add((ax, ay));
                    seg = MathF.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                    acc = 0;
                }
                acc += seg;
            }
            return new Track(pts.ToArray());
        }
    }

    /// <summary>
    /// Rows that wind back and forth down the screen, joined by half circles at the ends. The pearls
    /// come in from the left (or the right) on the first row and the Maw is at <paramref name="endX"/>
    /// on the last.
    /// </summary>
    public static Track Winding(float[] rows, bool fromLeft, float endX, float left = 8, float right = 56)
    {
        var b = new Builder(fromLeft ? -6 : 70, rows[0]);
        var goingRight = fromLeft;
        for (var i = 0; i < rows.Length; i++)
        {
            var last = i == rows.Length - 1;
            var to = last ? endX : goingRight ? right : left;
            b.Line(to, rows[i]);
            if (last) break;
            var r = (rows[i + 1] - rows[i]) / 2;
            var mid = rows[i] + r;
            if (goingRight) b.Arc(right, mid, r, -90, 90);
            else b.Arc(left, mid, r, -90, -270);
            goingRight = !goingRight;
        }
        return b.Build();
    }

    /// <summary>A spiral into a Maw at its centre, entered along a straight run from off the screen.</summary>
    public static Track Whorl(float cx, float cy, float r0, float r1, float turns, bool clockwise)
    {
        // Clockwise starts on the left and is entered from the left; anticlockwise mirrors it.
        var a0 = clockwise ? 180f : 0f;
        var a1 = a0 + (clockwise ? 360 : -360) * turns;
        var sx = cx + (clockwise ? -r0 : r0);
        return new Builder(clockwise ? -6 : 70, cy).Line(sx, cy).Spiral(cx, cy, r0, r1, a0, a1).Build();
    }

    /// <summary>A small spiral entered from the top edge, for the twin whorls.</summary>
    public static Track TopWhorl(float cx, float cy, float r0, float r1, float turns, bool clockwise)
    {
        var a1 = 270 + (clockwise ? 360 : -360) * turns;
        return new Builder(cx, -6).Line(cx, cy - r0).Spiral(cx, cy, r0, r1, 270, a1).Build();
    }
}

/// <summary>One solo stage: its channels, how many pearls each carries, how many colours, how fast.</summary>
public sealed record Stage(int Number, string Depth, Track[] Tracks, int[] Pearls, int Colours, float Speed);

public static class Stages
{
    public const int Count = 12;

    private static readonly float[] FourRows = { 7.5f, 20.5f, 33.5f, 46.5f };
    private static readonly float[] ThreeRows = { 9.5f, 25.5f, 41.5f };

    private static readonly Func<Stage>[] All =
    {
        // Shallows: winding rows, four colours.
        () => new Stage(1, "SHALLOWS", new[] { Track.Winding(FourRows, true, 14) }, new[] { 40 }, 4, 0.075f),
        () => new Stage(2, "SHALLOWS", new[] { Track.Winding(FourRows, false, 50) }, new[] { 46 }, 4, 0.08f),
        () => new Stage(3, "SHALLOWS", new[] { Track.Winding(ThreeRows, true, 12, 9, 54) }, new[] { 50 }, 4, 0.085f),
        () => new Stage(4, "SHALLOWS", new[] { Track.Winding(FourRows, false, 30) }, new[] { 56 }, 4, 0.09f),
        // Whorl: spirals into a Maw at the centre, five colours.
        () => new Stage(5, "WHORL", new[] { Track.Whorl(32, 28, 26, 7, 1.7f, true) }, new[] { 48 }, 5, 0.075f),
        () => new Stage(6, "WHORL", new[] { Track.Whorl(32, 28, 26, 7, 1.7f, false) }, new[] { 54 }, 5, 0.08f),
        () => new Stage(7, "WHORL", new[] { Track.Whorl(32, 27, 26, 6, 2f, true) }, new[] { 60 }, 5, 0.08f),
        () => new Stage(8, "WHORL", new[] { Track.Whorl(32, 27, 26, 6, 2f, false) }, new[] { 66 }, 5, 0.085f),
        // Twin: two chains at once.
        () => new Stage(9, "TWIN", new[] { Track.Winding(new[] { 7.5f, 20.5f }, true, 12), Track.Winding(new[] { 33.5f, 46.5f }, false, 52) },
            new[] { 26, 26 }, 5, 0.055f),
        () => new Stage(10, "TWIN", new[] { Track.Winding(new[] { 7.5f, 20.5f }, false, 52), Track.Winding(new[] { 33.5f, 46.5f }, true, 12) },
            new[] { 30, 30 }, 5, 0.058f),
        () => new Stage(11, "TWIN", new[] { Track.TopWhorl(16, 22, 14, 4, 1.3f, true), Track.TopWhorl(48, 22, 14, 4, 1.3f, false) },
            new[] { 28, 28 }, 5, 0.045f),
        () => new Stage(12, "TWIN", new[] { Track.Winding(new[] { 7.5f, 20.5f }, true, 12), Track.Winding(new[] { 33.5f, 46.5f }, true, 12) },
            new[] { 36, 36 }, 5, 0.06f),
    };

    /// <summary>
    /// Stage <paramref name="index"/> counted from 0. After the twelfth the depths come round again,
    /// each lap a little faster with a few more pearls.
    /// </summary>
    public static Stage Get(int index)
    {
        var lap = index / Count;
        var s = All[index % Count]();
        return s with
        {
            Number = index + 1,
            Pearls = s.Pearls.Select(p => p + lap * 4).ToArray(),
            Speed = s.Speed * (1 + 0.15f * lap),
        };
    }

    /// <summary>The duel: a spout at the centre feeds one channel down to player 1's Maw and the same channel, turned, up to player 2's.</summary>
    public static Track[] Duel()
    {
        var down = new Track.Builder(30, 35.5f).Line(54, 35.5f).Arc(54, 40, 4.5f, -90, 90).Line(10, 44.5f).Arc(10, 49, 4.5f, -90, -270).Line(42, 53.5f).Build();
        return new[] { down, down.Turned() };
    }
}
