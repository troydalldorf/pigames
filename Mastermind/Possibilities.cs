using System.Numerics;

namespace Mastermind;

/// <summary>
/// Every code still consistent with the clues so far, and how often each colour sits in each slot
/// among them. Holds at most 8^6 = 262,144 codes. Each code is packed three bits a peg, with its
/// colour counts packed alongside, so a classic filter is a few bit operations per code.
/// </summary>
public sealed class Possibilities
{
    private const int Bits = 3;
    private const int Digit = (1 << Bits) - 1;
    private readonly Variant variant;
    private readonly int[] codes;     // peg i in bits 3i..3i+2; ascending, so it can be searched
    private readonly int[] counts;    // how many pegs of colour c, in bits 3c..3c+2
    private readonly int[] heat = new int[MmRules.MaxPegs * MmRules.MaxColors];
    private readonly int lowBits;     // 001001...: the low bit of each peg's three

    public Possibilities(Variant variant)
    {
        this.variant = variant;
        Total = variant.Space;
        codes = new int[Total];
        counts = new int[Total];
        for (var i = 0; i < variant.Pegs; i++) lowBits |= 1 << (i * Bits);
        for (var i = 0; i < Total; i++)
        {
            var n = i;
            int packed = 0, colors = 0;
            for (var k = 0; k < variant.Pegs; k++)
            {
                var d = n % variant.Colors;
                n /= variant.Colors;
                packed |= d << (k * Bits);
                colors += 1 << (d * Bits);
            }
            codes[i] = packed;
            counts[i] = colors;
        }
        Count = Total;
        Recount();
    }

    public int Total { get; }
    public int Count { get; private set; }

    /// <summary>How many of the remaining codes have <paramref name="color"/> in <paramref name="slot"/>.</summary>
    public int Heat(int slot, int color) => heat[HeatIndex(slot, color)];

    /// <summary>A copy of the slot-by-colour counts, to show while a clue is still landing.</summary>
    public int[] HeatSnapshot() => (int[])heat.Clone();

    public static int HeatIndex(int slot, int color) => slot * MmRules.MaxColors + color;

    /// <summary>The <paramref name="index"/>th remaining code (0-based).</summary>
    public int[] Code(int index)
    {
        var digits = new int[variant.Pegs];
        Unpack(codes[index], digits);
        return digits;
    }

    public bool Contains(ReadOnlySpan<int> code) => Array.BinarySearch(codes, 0, Count, Pack(code)) >= 0;

    /// <summary>Keeps only the codes that would have given <paramref name="guess"/> the same marks.</summary>
    public void Apply(ReadOnlySpan<int> guess, Clue clue, ReadOnlySpan<int> spot)
    {
        Count = variant.Clues == ClueStyle.Spot ? FilterSpot(guess, spot) : FilterClassic(guess, clue);
        Recount();
    }

    private int FilterClassic(ReadOnlySpan<int> guess, Clue clue)
    {
        var packedGuess = Pack(guess);
        // The guess's colours (as bit offsets), each with how many times the guess holds it.
        Span<int> guessColors = stackalloc int[MmRules.MaxPegs];
        Span<int> guessTimes = stackalloc int[MmRules.MaxPegs];
        var distinct = 0;
        for (var c = 0; c < variant.Colors; c++)
        {
            var times = 0;
            foreach (var g in guess)
                if (g == c) times++;
            if (times == 0) continue;
            guessColors[distinct] = c * Bits;
            guessTimes[distinct++] = times;
        }
        var shared = clue.Exact + clue.Near;
        var kept = 0;
        for (var k = 0; k < Count; k++)
        {
            // A peg matches when all three of its bits agree: fold each difference into its low bit.
            var x = codes[k] ^ packedGuess;
            var differ = (x | x >> 1 | x >> 2) & lowBits;
            if (variant.Pegs - BitOperations.PopCount((uint)differ) != clue.Exact) continue;
            var colors = counts[k];
            var common = 0;
            for (var i = 0; i < distinct; i++) common += Math.Min(guessTimes[i], colors >> guessColors[i] & Digit);
            if (common != shared) continue;
            codes[kept] = codes[k];
            counts[kept++] = colors;
        }
        return kept;
    }

    private int FilterSpot(ReadOnlySpan<int> guess, ReadOnlySpan<int> spot)
    {
        Span<int> candidate = stackalloc int[variant.Pegs];
        Span<int> marks = stackalloc int[variant.Pegs];
        var kept = 0;
        for (var k = 0; k < Count; k++)
        {
            Unpack(codes[k], candidate);
            MmRules.Spot(guess, candidate, marks);
            if (!marks.SequenceEqual(spot)) continue;
            codes[kept] = codes[k];
            counts[kept++] = counts[k];
        }
        return kept;
    }

    private void Recount()
    {
        Array.Clear(heat);
        for (var k = 0; k < Count; k++)
        {
            var code = codes[k];
            for (var s = 0; s < variant.Pegs; s++) heat[s * MmRules.MaxColors + (code >> (s * Bits) & Digit)]++;
        }
    }

    private static void Unpack(int code, Span<int> digits)
    {
        for (var i = 0; i < digits.Length; i++) digits[i] = code >> (i * Bits) & Digit;
    }

    private static int Pack(ReadOnlySpan<int> code)
    {
        var value = 0;
        for (var i = 0; i < code.Length; i++) value |= code[i] << (i * Bits);
        return value;
    }
}
