namespace Chess.Rules;

/// <summary>
/// A puzzle, turned round if necessary so the player always has white and sits at the bottom.
/// Setup is the position before the opponent's move; Moves[0] is that move and the rest is the
/// solution, alternating the player's moves and the opponent's replies.
/// </summary>
public sealed record Puzzle(int Tier, string Setup, string[] Moves, int Rating, string Id)
{
    /// <summary>The player's moves in the solution.</summary>
    public int PlayerMoves => Moves.Length / 2;

    public string Title => Tier switch
    {
        1 => "MATE IN 1",
        2 => "MATE IN 2",
        _ => "WIN MATERIAL",
    };
}

public static class Puzzles
{
    private static IReadOnlyList<Puzzle>? all;

    /// <summary>The puzzle set, read once from the embedded resource.</summary>
    public static IReadOnlyList<Puzzle> All => all ??= Load();

    private static IReadOnlyList<Puzzle> Load()
    {
        using var stream = typeof(Puzzles).Assembly.GetManifestResourceStream("Chess.puzzles.txt")
                           ?? throw new InvalidOperationException("The puzzle set is missing from the Chess assembly.");
        using var reader = new StreamReader(stream);
        var list = new List<Puzzle>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var f = line.Split('|');
            list.Add(Normalise(int.Parse(f[0]), f[1], f[2].Split(' '), int.Parse(f[3]), f[4]));
        }
        return list;
    }

    /// <summary>Makes a puzzle where the player has black into the same puzzle with colours swapped.</summary>
    public static Puzzle Normalise(int tier, string fen, string[] moves, int rating, string id)
    {
        // The opponent moves first in the setup: if white makes that move, the player has black.
        var opponentIsWhite = fen.Split(' ')[1] == "w";
        if (!opponentIsWhite) return new Puzzle(tier, fen, moves, rating, id);
        return new Puzzle(tier, MirrorFen(fen), moves.Select(MirrorUci).ToArray(), rating, id);
    }

    public static string MirrorFen(string fen)
    {
        var parts = fen.Split(' ');
        static string Swap(string s) => new(s.Select(c => char.IsLetter(c) ? char.IsUpper(c) ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c) : c).ToArray());
        parts[0] = string.Join('/', Swap(parts[0]).Split('/').Reverse());
        parts[1] = parts[1] == "w" ? "b" : "w";
        if (parts.Length > 2 && parts[2] != "-")
        {
            var swapped = Swap(parts[2]);
            parts[2] = string.Concat("KQkq".Where(swapped.Contains));
        }
        if (parts.Length > 3 && parts[3] != "-") parts[3] = MirrorSquare(parts[3]);
        return string.Join(' ', parts);
    }

    public static string MirrorUci(string uci) => MirrorSquare(uci[..2]) + MirrorSquare(uci.Substring(2, 2)) + uci[4..];

    private static string MirrorSquare(string sq) => $"{sq[0]}{(char)('1' + '8' - sq[1])}";
}
