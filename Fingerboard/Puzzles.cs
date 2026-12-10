namespace Fingerboard;

/// <summary>A trick-shot setup: sink every cyan coin and the queen, never an orange blocker, in Par flicks.</summary>
public sealed record TrickPuzzle(string Name, int Par, (Kind Kind, double X, double Y)[] Pieces);

public static class Puzzles
{
    private const Kind C = Kind.Cyan, O = Kind.Orange, Q = Kind.Queen;

    // Layouts from the proposal prototype; the sim checks the perfect computer solves each in par.
    public static readonly TrickPuzzle[] All =
    {
        new("WARM UP", 1, new[] { (C, 32.0, 24.0) }),
        new("GUARDED", 1, new[] { (C, 14.0, 16.0), (O, 22.0, 22.0), (O, 18.0, 27.0) }),
        new("LONG RAIL", 1, new[] { (C, 5.0, 44.0) }),
        new("TWO CORNERS", 2, new[] { (C, 11.0, 15.0), (C, 53.0, 15.0) }),
        new("QUEEN GUARD", 1, new[] { (Q, 32.0, 14.0), (O, 26.0, 17.0), (O, 38.0, 17.0), (O, 32.0, 21.5) }),
        new("SPLIT", 1, new[] { (C, 32.0, 30.0), (C, 32.0, 25.9) }),
        new("KISS", 1, new[] { (C, 52.5, 11.5), (C, 48.8, 15.2) }),
        new("FULL HOUSE", 3, new[] { (C, 12.0, 30.0), (C, 50.0, 22.0), (Q, 32.0, 12.0), (O, 32.0, 26.0), (O, 44.0, 30.0) }),
    };
}
