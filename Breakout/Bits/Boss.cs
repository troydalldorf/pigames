namespace Breakout.Bits;

public enum BossKind
{
    None,
    /// <summary>World 2: a wide block that slides and drops embers.</summary>
    Furnace,
    /// <summary>World 3: a small core behind an orbiting ring of shields that come back.</summary>
    Warden,
    /// <summary>World 4: two phases; at half health it speeds up and drops embers in pairs.</summary>
    Core,
}

/// <summary>A boss: a block with health that the ball chips at. Embers it drops shrink a paddle they touch.</summary>
public class Boss
{
    public const int SatelliteSize = 3;
    private const int SatelliteBackAfter = 300;

    private readonly Random random;
    private float direction = 1;

    public Boss(BossKind kind, int hp, Random random)
    {
        Kind = kind;
        this.random = random;
        (W, H, Y, MaxHp) = kind switch
        {
            BossKind.Furnace => (24, 8, 12, 20),
            BossKind.Warden => (14, 8, 14, 24),
            _ => (20, 10, 11, 30),
        };
        if (hp > 0) MaxHp = hp;
        Hp = MaxHp;
        X = 32 - W / 2f;
        if (kind == BossKind.Warden)
        {
            for (var i = 0; i < 6; i++) Satellites.Add(new Satellite());
            PlaceSatellites();
        }
    }

    public BossKind Kind { get; }
    public float X { get; private set; }
    public int Y { get; }
    public int W { get; }
    public int H { get; }
    public int Hp { get; set; }
    public int MaxHp { get; }
    public int Flash { get; set; }

    /// <summary>Steps until it can be hurt again: a ball trapped between the boss and the ceiling can't shred it.</summary>
    public int Guard { get; set; }
    public int Age { get; private set; }
    public List<Satellite> Satellites { get; } = new();

    public bool PhaseTwo => Kind == BossKind.Core && Hp * 2 <= MaxHp;

    public string Name => Kind switch
    {
        BossKind.Furnace => "FURNACE",
        BossKind.Warden => "WARDEN",
        _ => "THE CORE",
    };

    /// <summary>Moves one step. Returns where to drop embers this step (x positions), if any.</summary>
    public IEnumerable<float> Update()
    {
        Age++;
        if (Flash > 0) Flash--;
        if (Guard > 0) Guard--;
        switch (Kind)
        {
            case BossKind.Warden:
                X = 32 - W / 2f + MathF.Sin(Age * 0.018f) * 12;
                PlaceSatellites();
                foreach (var s in Satellites.Where(s => !s.Alive && Age >= s.BackAt)) s.Alive = true;
                break;
            default:
                var speed = Kind == BossKind.Furnace ? 0.35f : PhaseTwo ? 0.65f : 0.3f;
                X += direction * speed;
                if (X < 2) { X = 2; direction = 1; }
                if (X > 62 - W) { X = 62 - W; direction = -1; }
                break;
        }

        var every = Kind switch { BossKind.Furnace => 60, BossKind.Warden => 75, _ => PhaseTwo ? 30 : 50 };
        if (Age % every != 0 || Age < 45) return Array.Empty<float>();
        if (PhaseTwo) return new[] { X + 1, X + W - 2 };
        return new[] { X + 2 + (float)random.NextDouble() * (W - 4) };
    }

    public bool Overlaps(float x, float y, int size) => x < X + W && x + size > X && y < Y + H && y + size > Y;

    public Satellite? SatelliteAt(float x, float y, int size) => Satellites.FirstOrDefault(s =>
        s.Alive && x < s.X + SatelliteSize && x + size > s.X && y < s.Y + SatelliteSize && y + size > s.Y);

    public void Break(Satellite s)
    {
        s.Alive = false;
        s.BackAt = Age + SatelliteBackAfter;
    }

    private void PlaceSatellites()
    {
        var cx = X + W / 2f;
        var cy = Y + H / 2f;
        for (var i = 0; i < Satellites.Count; i++)
        {
            var angle = i * MathF.PI / 3 + Age * 0.025f;
            Satellites[i].X = cx + MathF.Cos(angle) * 13 - 1;
            Satellites[i].Y = cy + MathF.Sin(angle) * 8.5f - 1;
        }
    }

    public class Satellite
    {
        public float X { get; set; }
        public float Y { get; set; }
        public bool Alive { get; set; } = true;
        public int BackAt { get; set; }
    }
}
