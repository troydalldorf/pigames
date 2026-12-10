namespace Mastermind;

/// <summary>How a guess is marked.</summary>
public enum ClueStyle
{
    /// <summary>The classic pins: how many pegs are right, and how many are the right colour in the wrong slot.</summary>
    Classic,
    /// <summary>Each peg gets its own mark, under it: right spot, right colour, or neither.</summary>
    Spot,
}

/// <summary>The shape of one code to crack.</summary>
public sealed record Variant(int Pegs, int Colors, int Rows, ClueStyle Clues)
{
    public static readonly Variant Standard = new(4, 6, 10, ClueStyle.Classic);

    /// <summary>How many codes there are.</summary>
    public int Space => (int)Math.Pow(Colors, Pegs);

    /// <summary>About how many yes/no questions the code is worth: scores scale with it.</summary>
    public int Difficulty => (int)Math.Round(Math.Log2(Space));
}

public readonly record struct Clue(int Exact, int Near);

/// <summary>Marking guesses, and making codes.</summary>
public static class MmRules
{
    public const int MaxPegs = 6;
    public const int MaxColors = 8;

    /// <summary>Spot marks: what each peg of a Spot-clued guess learns.</summary>
    public const int Miss = 0, Near = 1, Exact = 2;

    public static Clue Score(ReadOnlySpan<int> guess, ReadOnlySpan<int> secret)
    {
        Span<int> inGuess = stackalloc int[MaxColors];
        Span<int> inSecret = stackalloc int[MaxColors];
        var exact = 0;
        for (var i = 0; i < guess.Length; i++)
        {
            if (guess[i] == secret[i]) exact++;
            else
            {
                inGuess[guess[i]]++;
                inSecret[secret[i]]++;
            }
        }
        var near = 0;
        for (var c = 0; c < MaxColors; c++) near += Math.Min(inGuess[c], inSecret[c]);
        return new Clue(exact, near);
    }

    /// <summary>
    /// Marks each peg. Right spots are marked first; then, left to right, a peg of a colour the code
    /// still has unmatched is marked Near. A colour the code holds once is only marked once.
    /// </summary>
    public static void Spot(ReadOnlySpan<int> guess, ReadOnlySpan<int> secret, Span<int> marks)
    {
        Span<int> left = stackalloc int[MaxColors];
        for (var i = 0; i < guess.Length; i++)
        {
            if (guess[i] == secret[i]) marks[i] = Exact;
            else
            {
                marks[i] = Miss;
                left[secret[i]]++;
            }
        }
        for (var i = 0; i < guess.Length; i++)
        {
            if (marks[i] == Exact || left[guess[i]] == 0) continue;
            marks[i] = Near;
            left[guess[i]]--;
        }
    }

    public static int[] RandomCode(Variant variant, Random random)
    {
        var code = new int[variant.Pegs];
        for (var i = 0; i < code.Length; i++) code[i] = random.Next(variant.Colors);
        return code;
    }
}

