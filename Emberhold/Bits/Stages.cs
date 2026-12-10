namespace Emberhold.Bits;

public enum Theme { Village, Cliffs, Fen }

/// <summary>Something that walks or runs in from one side, some ticks after its wave locks the screen.</summary>
public sealed record Spawn(FoeKind Kind, int Side, int Delay, MountKind? Mount = null);

/// <summary>The camera stops at <paramref name="At"/> until every foe of the wave is beaten.</summary>
public sealed record Wave(int At, Spawn[] Spawns, string? Banner = null);

/// <summary>A patch of bog water: everyone wading in it moves at half speed.</summary>
public sealed record Pool(float X0, float X1, float Z0, float Z1)
{
    public bool Holds(float x, float z) => x >= X0 && x <= X1 && z >= Z0 && z <= Z1;
}

public sealed record Stage(int Number, string Name, Theme Theme, Wave[] Waves, Pool[] Pools, float[] Lanterns)
{
    public const int Length = 584;
    public bool Gusts => Theme == Theme.Cliffs;
    public bool Dark => Theme == Theme.Fen;

    private const int Right = 1, Left = -1;
    private static Spawn S(FoeKind k, int side, int delay) => new(k, side, delay);
    private static Spawn Rider(MountKind m, int side, int delay) => new(FoeKind.Rider, side, delay, m);

    public static Stage Get(int n) => n switch { 2 => Cliffs(), 3 => Fen(), _ => Road() };
    public const int Count = 3;

    /// <summary>Stage 1: a burning village at night.</summary>
    public static Stage Road() => new(1, "EMBER ROAD", Theme.Village, new[]
    {
        new Wave(36, new[] { S(FoeKind.Grunt, Right, 0), S(FoeKind.Grunt, Right, 40), S(FoeKind.Grunt, Left, 90) }),
        new Wave(150, new[] { Rider(MountKind.Tusker, Right, 0), S(FoeKind.Grunt, Right, 30), S(FoeKind.Grunt, Left, 70) }),
        new Wave(270, new[] { S(FoeKind.Imp, Left, 0), S(FoeKind.Spear, Right, 20), S(FoeKind.Spear, Left, 60), S(FoeKind.Grunt, Right, 110) }),
        new Wave(390, new[] { Rider(MountKind.Scorchtail, Right, 0), S(FoeKind.Grunt, Left, 30), S(FoeKind.Spear, Right, 80), S(FoeKind.Grunt, Right, 130) }),
        new Wave(520, new[] { S(FoeKind.Kilnwarden, Right, 40), S(FoeKind.Grunt, Left, 10) }, "KILNWARDEN")
    }, Array.Empty<Pool>(), Array.Empty<float>());

    /// <summary>Stage 2: a cliff path in a gale. Gusts shove everyone along the road.</summary>
    public static Stage Cliffs() => new(2, "SALTWIND", Theme.Cliffs, new[]
    {
        new Wave(40, new[] { S(FoeKind.Grunt, Right, 0), S(FoeKind.Slinger, Right, 30), S(FoeKind.Grunt, Left, 60) }),
        new Wave(160, new[] { S(FoeKind.Spear, Right, 0), S(FoeKind.Spear, Left, 30), S(FoeKind.Slinger, Right, 80) }),
        new Wave(280, new[] { Rider(MountKind.Tusker, Right, 0), S(FoeKind.Imp, Left, 20), S(FoeKind.Grunt, Left, 40), S(FoeKind.Slinger, Right, 90) }),
        new Wave(400, new[] { Rider(MountKind.Scorchtail, Left, 0), S(FoeKind.Spear, Right, 40), S(FoeKind.Grunt, Right, 80), S(FoeKind.Slinger, Left, 120) }),
        new Wave(520, new[] { S(FoeKind.GaleSister, Right, 40), S(FoeKind.Slinger, Left, 20) }, "GALE SISTER")
    }, Array.Empty<Pool>(), Array.Empty<float>());

    /// <summary>Stage 3: a night bog lit only by lanterns, with pools of slow water.</summary>
    public static Stage Fen() => new(3, "FENMIRE", Theme.Fen, new[]
    {
        new Wave(40, new[] { S(FoeKind.Grunt, Right, 0), S(FoeKind.Leech, Left, 20), S(FoeKind.Leech, Right, 40), S(FoeKind.Grunt, Left, 80) }),
        new Wave(160, new[] { S(FoeKind.Spear, Right, 0), S(FoeKind.Slinger, Left, 40), S(FoeKind.Leech, Right, 60), S(FoeKind.Leech, Left, 90) }),
        new Wave(280, new[] { Rider(MountKind.Scorchtail, Right, 0), S(FoeKind.Imp, Left, 30), S(FoeKind.Grunt, Left, 60), S(FoeKind.Spear, Right, 110) }),
        new Wave(400, new[] { Rider(MountKind.Tusker, Left, 0), Rider(MountKind.Scorchtail, Right, 60), S(FoeKind.Leech, Right, 100), S(FoeKind.Grunt, Left, 120) }),
        new Wave(520, new[] { S(FoeKind.MireMother, Right, 40) }, "MIRE MOTHER")
    }, new[]
    {
        new Pool(88, 120, 4, 12), new Pool(196, 228, 12, 20), new Pool(326, 350, 2, 9), new Pool(458, 490, 10, 18), new Pool(540, 566, 3, 10)
    }, new float[] { 18, 92, 168, 244, 318, 394, 468, 530, 572 });
}
