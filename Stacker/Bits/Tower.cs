namespace Stacker.Bits;

public enum DropKind { Miss, Cut, Perfect }

/// <summary>One floor of the tower, in pixels across the lane. The plinth is the grey floor 0.</summary>
public readonly record struct Row(int X, int Width, int Hue, bool Plinth = false);

/// <summary>What a drop did. For a cut, (CutX, CutWidth) is the piece that sheared off; for a miss, the whole row.</summary>
public record DropResult(DropKind Kind, int X, int Width, int CutX, int CutWidth, bool Grew, bool EarnedBrace, bool NewZone, int Streak);

/// <summary>
/// The rules of one tower, with no drawing: the floors so far, the row sliding above them, and the
/// drop. Positions are whole pixels across the lane (64 wide alone, 32 in a duel); each floor is
/// <see cref="RowHeight"/> pixels tall. Call <see cref="Step"/> 60 times a second.
/// </summary>
public class Tower
{
    public const int TicksPerSecond = 60;
    public const int RowHeight = 3;
    public const int ZoneFloors = 15;
    public const float MaxSpeed = 72;
    public const float JetstreamPace = 0.8f;
    public const float GustBoost = 1.3f;
    public static readonly string[] ZoneNames = { "STREET", "CLOUDS", "JETSTREAM", "ORBIT" };

    private float phase;

    public Tower(int width)
    {
        Width = width;
        StartWidth = (int)MathF.Round(width * 0.375f);
        Rows.Add(new Row((width - StartWidth) / 2, StartWidth, 0, true));
        NextRow();
    }

    public int Width { get; }
    public int StartWidth { get; }
    public List<Row> Rows { get; } = new();
    public Row Top => Rows[^1];
    public int Floors => Rows.Count - 1;
    public int Zone => ZoneOf(Floors);

    /// <summary>The sliding row: its left edge (fractional while it moves), width and direction.</summary>
    public float X { get; private set; }
    public int RowWidth { get; private set; }
    public int Dir { get; private set; }

    public int Streak { get; private set; }
    public int Perfects { get; private set; }
    public int Braces { get; private set; }
    public bool Braced { get; private set; }
    public int GustTicks { get; set; }
    public int Ticks { get; private set; }
    public int RowTicks { get; private set; }

    public static int ZoneOf(int floors) => Math.Min(3, floors / ZoneFloors);
    public static int HueOf(int floor) => (14 + floor * 11) % 360;

    /// <summary>Pixels a second on a 64-wide tower at this height. A 32-wide tower moves half as fast, so a pass takes as long.</summary>
    public static float BaseSpeed(int floors) => Math.Min(22 + floors * 1.3f, MaxSpeed);

    public float SpeedPerTick
    {
        get
        {
            var v = BaseSpeed(Floors) * Width / 64f;
            if (Braced) v *= 0.5f;
            if (GustTicks > 0) v *= GustBoost;
            return v / TicksPerSecond;
        }
    }

    /// <summary>In orbit the row's signal drops out for 0.3 s in every 1.5 s.</summary>
    public bool RowVisible => Zone < 3 || Ticks % 90 < 72;

    public void Step()
    {
        Ticks++;
        RowTicks++;
        if (GustTicks > 0) GustTicks--;
        var span = Math.Max(1, Width - RowWidth);
        var v = SpeedPerTick;
        if (Zone == 2)
        {
            // Jetstream: eased, slow at the edges and fast through the middle. A little slower on average,
            // so the middle (about 1.26 times the usual speed) doesn't jump too far between frames on the box.
            phase += MathF.PI * v * JetstreamPace / span;
            X = span * (1 - MathF.Cos(phase)) / 2;
            Dir = MathF.Sin(phase) >= 0 ? 1 : -1;
            return;
        }
        X += Dir * v;
        if (X <= 0) { X = -X; Dir = 1; }
        if (X >= span) { X = 2 * span - X; Dir = -1; }
        X = Math.Clamp(X, 0, span);
    }

    /// <summary>
    /// Drops the row where the player saw it. Within <paramref name="tolerance"/> pixels of the floor below
    /// is perfect: it snaps into line and keeps its width.
    /// </summary>
    public DropResult Drop(int seenX, int tolerance = 1)
    {
        var top = Top;
        var x = Math.Clamp(seenX, 0, Width - RowWidth);
        var a = Math.Max(x, top.X);
        var b = Math.Min(x + RowWidth, top.X + top.Width);
        if (b <= a)
        {
            Streak = 0;
            return new DropResult(DropKind.Miss, x, RowWidth, x, RowWidth, false, false, false, 0);
        }

        var hue = HueOf(Rows.Count);
        DropResult result;
        if (Math.Abs(x - top.X) <= tolerance)
        {
            var nx = top.X;
            var nw = RowWidth;
            Streak++;
            Perfects++;
            var grew = Streak >= 3 && nw < StartWidth;
            if (grew)
            {
                nw = Math.Min(StartWidth, nw + 2);
                nx = Math.Clamp(nx - 1, 0, Width - nw);
            }
            var earned = Perfects % 5 == 0 && Braces == 0;
            if (earned) Braces = 1;
            Rows.Add(new Row(nx, nw, hue));
            result = new DropResult(DropKind.Perfect, nx, nw, 0, 0, grew, earned, false, Streak);
        }
        else
        {
            Streak = 0;
            Rows.Add(new Row(a, b - a, hue));
            var (cx, cw) = x < a ? (x, a - x) : (b, x + RowWidth - b);
            result = new DropResult(DropKind.Cut, a, b - a, cx, cw, false, false, false, 0);
        }
        result = result with { NewZone = ZoneOf(Floors) != ZoneOf(Floors - 1) };
        NextRow();
        return result;
    }

    /// <summary>Halves the next row's speed, if a brace is held. Returns whether it did.</summary>
    public bool UseBrace()
    {
        if (Braces == 0 || Braced) return false;
        Braces = 0;
        Braced = true;
        return true;
    }

    private void NextRow()
    {
        RowWidth = Top.Width;
        var fromRight = Rows.Count % 2 == 0;
        X = fromRight ? Width - RowWidth : 0;
        Dir = fromRight ? -1 : 1;
        phase = fromRight ? MathF.PI : 0;
        Braced = false;
        RowTicks = 0;
    }
}
