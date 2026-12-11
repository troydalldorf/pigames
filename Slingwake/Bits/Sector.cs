namespace Slingwake.Bits;

public enum Nebula { Ember, Veil, Ion }

public enum Boss { None, Anchor, Twins, Maw }

/// <summary>One wave of foes. A sector's second wave comes in once the first is cleared.</summary>
public sealed record Wave(int Drones, int Lancers, int Bulwarks, int Reelers, int Mines, int Junk = 0);

/// <summary>
/// The run: twelve sectors to a loop, four to a nebula, the fourth a boss. Then round again about
/// 15% faster. Ember reach is open space; Veil drift adds gas that hides foes; Ion storm adds
/// walls that pulse deadly and clouds that cut ropes.
/// </summary>
public sealed record Sector(int Number, Nebula Nebula, Boss Boss, float Speed, Wave[] Waves, int Posts, int Cycle)
{
    public const int Loop = 12;

    private static readonly Wave[][] Table =
    {
        new[] { new Wave(4, 0, 0, 0, 2), new Wave(5, 1, 0, 0, 1) },
        new[] { new Wave(5, 1, 0, 0, 2, 1), new Wave(6, 2, 0, 0, 1) },
        new[] { new Wave(5, 1, 1, 0, 2), new Wave(6, 2, 1, 0, 1, 1) },
        Array.Empty<Wave>(),
        new[] { new Wave(5, 1, 1, 0, 2), new Wave(5, 1, 0, 1, 2) },
        new[] { new Wave(6, 2, 1, 1, 2), new Wave(6, 1, 1, 1, 2, 1) },
        new[] { new Wave(6, 2, 1, 1, 3), new Wave(7, 2, 2, 1, 2) },
        Array.Empty<Wave>(),
        new[] { new Wave(6, 2, 1, 1, 3), new Wave(6, 2, 1, 1, 2) },
        new[] { new Wave(7, 2, 2, 1, 3), new Wave(8, 2, 1, 2, 2, 1) },
        new[] { new Wave(8, 3, 2, 2, 3), new Wave(8, 2, 2, 2, 3) },
        Array.Empty<Wave>(),
    };

    private static readonly int[] PostTable = { 0, 0, 1, 0, 0, 2, 1, 0, 2, 1, 2, 0 };

    public static Sector Get(int number)
    {
        var cycle = (number - 1) / Loop;
        var k = (number - 1) % Loop;
        var nebula = (Nebula)(k / 4);
        var boss = k % 4 == 3 ? (Boss)(k / 4 + 1) : Boss.None;
        var speed = (0.85f + 0.04f * k) * MathF.Pow(1.15f, cycle);
        var waves = Table[k].Select(w => cycle == 0 ? w : w with { Drones = w.Drones + cycle * 2, Lancers = w.Lancers + cycle }).ToArray();
        return new Sector(number, nebula, boss, speed, waves, PostTable[k], cycle);
    }

    public bool Gas => Nebula == Nebula.Veil && Boss == Boss.None;
    public bool Storm => Nebula == Nebula.Ion && Boss == Boss.None;
    /// <summary>The boss is beaten after this sector: time to pick an upgrade.</summary>
    public bool UpgradeAfter => Boss != Boss.None;

    public string NebulaName => Nebula switch { Nebula.Veil => "VEIL DRIFT", Nebula.Ion => "ION STORM", _ => "EMBER REACH" };

    public string BossName => Boss switch { Boss.Anchor => "THE ANCHOR", Boss.Twins => "THE TWINS", Boss.Maw => "THE MAW", _ => "" };
}

/// <summary>A Shred Trial: one short room with one rule, against a par time.</summary>
public sealed record Trial(string Name, string Rule, bool Gun, bool Storm, int ParSeconds, Wave Wave, int Posts, bool Anchor = false)
{
    public static readonly Trial[] All =
    {
        new("SLING", "NO GUN", false, false, 25, new Wave(5, 0, 0, 0, 3), 0),
        new("SHRED", "NO GUN", false, false, 35, new Wave(0, 0, 3, 0, 1, 2), 0),
        new("SWING", "NO GUN", false, false, 35, new Wave(0, 4, 0, 0, 2), 3),
        new("LASH", "NO GUN", false, false, 30, new Wave(4, 0, 0, 0, 0, 3), 0),
        new("ANCHOR", "", true, false, 45, new Wave(0, 0, 0, 0, 2), 0, true),
        new("STORM", "", true, true, 45, new Wave(5, 1, 1, 1, 3), 2),
    };

    public const int TimeLimitSeconds = 90;
}
