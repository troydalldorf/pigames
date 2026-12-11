namespace Breachline.Bits;

/// <summary>One leg of the run. The map is generated from <see cref="Seed"/>, so it's the same every time.</summary>
public sealed record Sector(
    int Index, string Name, int Length, bool Night, bool HasGate, bool HasTrack,
    int SpawnEvery, int Cap, float GrenadierShare, int Seed)
{
    public static readonly Sector[] All =
    {
        new(0, "GREEN FORD", 1150, false, false, false, 120, 6, 0.15f, 11),
        new(1, "FUEL YARD", 1150, false, false, true, 100, 7, 0.2f, 23),
        new(2, "NIGHT GORGE", 1100, true, false, false, 130, 5, 0.1f, 37),
        new(3, "IRON GATE", 500, false, true, false, 110, 7, 0.25f, 41),
    };

    public static int Count => All.Length;
}
