namespace PacificWings.Bits;

internal enum Formation
{
    // Midway's formations, unchanged.
    East, West, Loop, Line, Bombers, Boats, Flagship,
    // New sectors.
    Subs, TorpedoBoats, DiveBombers, Lights, Nests, Chasers,
    // Bosses.
    Tender, FlyingBoat, Battery, Cruiser, Fortress, Battleship
}

internal enum SectorStyle { Midway, Coral, Typhoon, Atoll, Convoy, Ember, Iron }

/// <summary>
/// One sector of the campaign: a name, a look and its sorties. Each sortie is a list of waves;
/// a sortie ends when its last wave is gone. Midway is today's five sorties exactly.
/// </summary>
internal sealed record Sector(int Number, string Name, SectorStyle Style, Formation[][] Sorties)
{
    public bool Night => Style == SectorStyle.Atoll;
    public bool Storm => Style == SectorStyle.Typhoon;
    public bool Land => Style == SectorStyle.Ember;
    public bool Convoy => Style == SectorStyle.Convoy;
    /// <summary>The sortie (1-based) from which the scroll runs backwards: the run home.</summary>
    public int ReverseFrom => Style == SectorStyle.Iron ? 4 : 99;
    public bool Last => Number == All.Length;
    /// <summary>How hard enemies shoot and fly: Midway's sortie number, and a gentler ramp for each later sector.</summary>
    public int Level(int sortie) => Style == SectorStyle.Midway ? sortie : Math.Min(7, 1 + Number / 2 + sortie / 2);

    private static Formation[] S(params Formation[] waves) => waves;

    public static readonly Sector[] All =
    {
        new(1, "MIDWAY", SectorStyle.Midway, new[]
        {
            S(Formation.East, Formation.West, Formation.Line, Formation.Bombers),
            S(Formation.Line, Formation.Loop, Formation.Boats, Formation.West),
            S(Formation.West, Formation.Bombers, Formation.East, Formation.Loop, Formation.Boats),
            S(Formation.Boats, Formation.Loop, Formation.Bombers, Formation.Line, Formation.East),
            S(Formation.Loop, Formation.West, Formation.Boats, Formation.Bombers, Formation.Flagship)
        }),
        new(2, "CORAL SHOALS", SectorStyle.Coral, new[]
        {
            S(Formation.Subs, Formation.East, Formation.Subs, Formation.Boats),
            S(Formation.Line, Formation.Subs, Formation.West, Formation.Subs),
            S(Formation.Subs, Formation.Loop, Formation.Subs, Formation.Bombers),
            S(Formation.Subs, Formation.East, Formation.Tender)
        }),
        new(3, "TYPHOON LINE", SectorStyle.Typhoon, new[]
        {
            S(Formation.East, Formation.West, Formation.Bombers, Formation.Line),
            S(Formation.Loop, Formation.East, Formation.Boats, Formation.West),
            S(Formation.Bombers, Formation.Loop, Formation.Line, Formation.East),
            S(Formation.West, Formation.East, Formation.FlyingBoat)
        }),
        new(4, "BLACK ATOLL", SectorStyle.Atoll, new[]
        {
            S(Formation.Lights, Formation.East, Formation.Boats, Formation.West),
            S(Formation.Lights, Formation.Loop, Formation.Lights, Formation.Boats),
            S(Formation.East, Formation.Lights, Formation.Bombers, Formation.West),
            S(Formation.Lights, Formation.Loop, Formation.Battery)
        }),
        new(5, "CONVOY LANE", SectorStyle.Convoy, new[]
        {
            S(Formation.DiveBombers, Formation.East, Formation.TorpedoBoats, Formation.West),
            S(Formation.DiveBombers, Formation.Loop, Formation.TorpedoBoats, Formation.DiveBombers),
            S(Formation.East, Formation.DiveBombers, Formation.TorpedoBoats, Formation.Bombers),
            S(Formation.DiveBombers, Formation.TorpedoBoats, Formation.Cruiser)
        }),
        new(6, "EMBER ISLE", SectorStyle.Ember, new[]
        {
            S(Formation.Nests, Formation.East, Formation.Nests, Formation.West),
            S(Formation.Loop, Formation.Nests, Formation.Bombers, Formation.Nests),
            S(Formation.Nests, Formation.East, Formation.Line, Formation.Nests),
            S(Formation.Nests, Formation.West, Formation.Fortress)
        }),
        new(7, "IRON TIDE", SectorStyle.Iron, new[]
        {
            S(Formation.Boats, Formation.East, Formation.Bombers, Formation.West),
            S(Formation.Loop, Formation.Boats, Formation.Line, Formation.Subs),
            S(Formation.Battleship),
            S(Formation.Chasers, Formation.Chasers, Formation.Chasers, Formation.Chasers)
        })
    };
}
