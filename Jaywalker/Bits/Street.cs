using System.Drawing;

namespace Jaywalker.Bits;

public enum RowKind { Grass, Yard, Bank, Road, Freeway, Rail, River }

public enum VehicleKind { Car, Truck, Log, Train, Rocket }

public class Vehicle
{
    /// <summary>Left edge in columns. Wrapping vehicles count from <see cref="Street.Lead"/> columns off the left edge.</summary>
    public float X;
    public int Length;
    public VehicleKind Kind;
    public Color Color;
    /// <summary>Cars, trucks and logs go round and round; trains and rockets cross once and are gone.</summary>
    public bool Wraps = true;
    /// <summary>Columns a tick, signed. Zero means the row's own speed and direction.</summary>
    public float OwnVelocity;
    public int Frozen;
    public int SkimmedAt = -999;
    public int Id;
    /// <summary>How far it moved on the last tick, so whoever rides it moves the same.</summary>
    public float Moved;

    public bool Rideable => Kind is VehicleKind.Truck or VehicleKind.Log;
}

public class Row
{
    public RowKind Kind;
    public int Index;
    public int Dir = 1;
    public float Speed;
    public float TrainTimer;
    /// <summary>The crosswalk at the start of each street: a checkpoint.</summary>
    public bool Checkpoint;
    public bool Reached;
    public readonly List<Vehicle> Vehicles = new();

    public bool Safe => Kind is RowKind.Grass or RowKind.Yard or RowKind.Bank;
    public bool Roadway => Kind is RowKind.Road or RowKind.Freeway;
}

/// <summary>
/// The street: rows of grass, road, rail and river, each with its traffic. In the solo game it goes up
/// forever, through four streets of <see cref="StreetRows"/> rows (suburb, rail yard, river, freeway) that
/// loop faster and start mixing. In Crossfire it is one screen of 16 rows, kerb to kerb.
/// Rows count up from the bottom; columns from the left, 16 of them, 4 pixels each.
/// </summary>
public class Street
{
    public const int Columns = 16, Span = 26, Lead = 5, StreetRows = 34, CrossfireRows = 16;
    public const float TrainSpeed = 1.1f, TrainWarning = 40;
    public static readonly string[] Names = { "SUBURB", "RAIL YARD", "RIVER", "FREEWAY" };

    private static readonly RowKind[] SafeKinds = { RowKind.Grass, RowKind.Yard, RowKind.Bank, RowKind.Grass };
    private static readonly RowKind[][] Hazards =
    {
        new[] { RowKind.Road, RowKind.Road, RowKind.Road },
        new[] { RowKind.Rail, RowKind.Road, RowKind.Rail },
        new[] { RowKind.River, RowKind.River, RowKind.River },
        new[] { RowKind.Freeway, RowKind.Freeway, RowKind.Road },
    };
    private static readonly RowKind[] CrossfireHazards = { RowKind.Road, RowKind.Road, RowKind.Freeway, RowKind.Rail, RowKind.River };
    public static readonly Color[] Paint =
    {
        Color.FromArgb(255, 74, 61), Color.FromArgb(255, 210, 63), Color.FromArgb(61, 139, 255), Color.FromArgb(196, 91, 255),
        Color.FromArgb(255, 143, 199), Color.FromArgb(244, 241, 232), Color.FromArgb(61, 220, 151),
    };
    public static readonly Color TrainRed = Color.FromArgb(142, 34, 50);

    private readonly Random random;
    private readonly List<Row> rows = new();
    private readonly Row verge = new() { Kind = RowKind.Grass, Index = -1 };
    private readonly bool crossfire;
    private readonly int level;
    private int run, nextId;

    /// <param name="round">Crossfire only: each round's street is a little faster.</param>
    public Street(int seed, bool crossfire = false, int round = 0)
    {
        random = new Random(seed);
        this.crossfire = crossfire;
        level = round;
        if (crossfire) BuildCrossfire();
    }

    /// <summary>All traffic runs this many times faster (the Rush mutator, Sudden Rush).</summary>
    public float Rush { get; set; } = 1;
    /// <summary>-1 while the Reverse mutator has every lane running backwards.</summary>
    public float Reverse { get; set; } = 1;

    public int Count => rows.Count;
    public Row this[int i] => i >= 0 && i < rows.Count ? rows[i] : verge;

    public static int StreetOf(int row) => Math.Max(0, row) / StreetRows;
    public static int BiomeOf(int row) => StreetOf(row) % 4;

    public void EnsureRows(int last)
    {
        if (crossfire) return;
        while (rows.Count <= last) rows.Add(MakeRow(rows.Count));
    }

    private Row MakeRow(int i)
    {
        var lvl = StreetOf(i);
        var biome = lvl % 4;
        if (i < 3 || i % StreetRows == 0 || run <= 0)
        {
            if (i >= 3) run = 2 + Math.Min(4, lvl) + random.Next(2);
            return new Row { Kind = SafeKinds[biome], Index = i, Checkpoint = i > 0 && i % StreetRows == 0 };
        }
        run--;
        var kind = Hazards[biome][random.Next(3)];
        if (lvl >= 4 && random.NextDouble() < 0.3) kind = Hazards[random.Next(4)][random.Next(3)];
        return Hazard(kind, i, lvl);
    }

    private void BuildCrossfire()
    {
        for (var i = 0; i < CrossfireRows; i++)
        {
            if (i == 0 || i == CrossfireRows - 1) rows.Add(new Row { Kind = RowKind.Grass, Index = i });
            else if (i == 8) rows.Add(new Row { Kind = RowKind.Yard, Index = i });
            else rows.Add(Hazard(CrossfireHazards[random.Next(CrossfireHazards.Length)], i, level));
        }
    }

    private Row Hazard(RowKind kind, int i, int lvl)
    {
        var m = 1 + lvl * 0.12f;
        var row = new Row { Kind = kind, Index = i, Dir = random.Next(2) == 0 ? 1 : -1 };
        if (kind == RowKind.Rail)
        {
            row.Speed = TrainSpeed;
            row.TrainTimer = 40 + random.Next(120);
            return row;
        }
        var n = 3;
        float speed;
        if (kind == RowKind.Road)
        {
            n = 2 + random.Next(2);
            speed = Rand(0.05f, 0.09f) * m;
        }
        else if (kind == RowKind.Freeway) speed = Rand(0.11f, 0.18f) * m;
        else speed = Rand(0.03f, 0.065f) * m;
        row.Speed = Math.Min(speed, 0.35f);
        var gap = Span / (float)n;
        for (var k = 0; k < n; k++)
        {
            int length;
            VehicleKind vk;
            if (kind == RowKind.River)
            {
                length = 3 + random.Next(3);
                vk = VehicleKind.Log;
            }
            else if (kind == RowKind.Road && random.NextDouble() < 0.4)
            {
                length = 4;
                vk = VehicleKind.Truck;
            }
            else
            {
                length = 2 + (kind == RowKind.Freeway && random.NextDouble() < 0.4 ? 1 : 0);
                vk = VehicleKind.Car;
            }
            row.Vehicles.Add(new Vehicle
            {
                X = k * gap + (float)random.NextDouble() * Math.Max(0, gap - length - 3),
                Length = length, Kind = vk, Color = Paint[random.Next(Paint.Length)], Id = nextId++,
            });
        }
        return row;
    }

    /// <summary>Moves the traffic in rows <paramref name="from"/> to <paramref name="to"/>; ts slows time (Overdrive).</summary>
    public void Move(int from, int to, float ts)
    {
        from = Math.Max(0, from);
        to = Math.Min(rows.Count - 1, to);
        for (var i = from; i <= to; i++)
        {
            var row = rows[i];
            if (row.Safe) continue;
            foreach (var v in row.Vehicles)
            {
                if (v.Frozen > 0)
                {
                    v.Frozen--;
                    v.Moved = 0;
                    continue;
                }
                v.Moved = Velocity(row, v) * ts;
                v.X = v.Wraps ? Wrap(v.X + v.Moved) : v.X + v.Moved;
            }
            row.Vehicles.RemoveAll(v => !v.Wraps && (v.X < -40 || v.X > Columns + 40));
            if (row.Kind != RowKind.Rail || HasTrain(row)) continue;
            row.TrainTimer -= ts * Rush;
            if (row.TrainTimer > 0) continue;
            var sign = row.Dir * Reverse;
            row.Vehicles.Add(new Vehicle
            {
                X = sign > 0 ? -30 : Columns, Length = 30, Kind = VehicleKind.Train, Color = TrainRed, Wraps = false, Id = nextId++,
            });
            row.TrainTimer = 70 + random.Next(140);
        }
    }

    public float Velocity(Row row, Vehicle v) => (v.OwnVelocity != 0 ? v.OwnVelocity : row.Dir * Reverse * row.Speed) * Rush;

    private static float Wrap(float x) => (x % Span + Span) % Span;

    public static bool HasTrain(Row row) => row.Vehicles.Any(v => v.Kind == VehicleKind.Train);

    /// <summary>The crossing lights are flashing: a train is about to come through.</summary>
    public static bool TrainComing(Row row) => row.Kind == RowKind.Rail && !HasTrain(row) && row.TrainTimer < TrainWarning;

    public static float ScreenX(Vehicle v) => v.Wraps ? v.X - Lead : v.X;

    /// <summary>The vehicle under the middle of a walker standing at column c. A positive margin needs a
    /// deeper overlap (a hit), a negative one is forgiving (a foothold).</summary>
    public static Vehicle? Under(Row row, float c, float margin)
    {
        var pc = c + 0.5f;
        foreach (var v in row.Vehicles)
        {
            var x = ScreenX(v);
            if (pc > x + margin && pc < x + v.Length - margin) return v;
        }
        return null;
    }

    /// <summary>Where a vehicle will be after t more ticks, if nothing changes (for the computer walker).</summary>
    public float PredictX(Row row, Vehicle v, int t)
    {
        var moving = Math.Max(0, t - v.Frozen);
        var x = v.X + Velocity(row, v) * moving;
        return v.Wraps ? Wrap(x) - Lead : x;
    }

    /// <summary>A rocket car fired at a rival: comes in from one side, fast, once.</summary>
    public void SendRocket(Row row, float sign, Color color)
    {
        row.Vehicles.Add(new Vehicle
        {
            X = sign > 0 ? -3 : Columns + 1, Length = 2, Kind = VehicleKind.Rocket, Color = color, Wraps = false,
            OwnVelocity = 0.5f * sign, Id = nextId++,
        });
    }

    private float Rand(float min, float max) => min + (float)random.NextDouble() * (max - min);
}
