using System.Drawing;

namespace Tetris.Bits;

/// <summary>
/// The seven pieces: their cells in each rotation and their colours. Piece numbers 0-6 are
/// I, L, J, O, S, Z, T. On a board, a cell holds the piece number + 1, or <see cref="Garbage"/>.
/// </summary>
public static class Pieces
{
    public const int Count = 7;
    public const int T = 6;
    public const int Garbage = 8;

    // 4x4 bit masks, one per rotation, top-left bit first (the same shapes as Tetromino.cs).
    private static readonly int[][] Masks =
    {
        new[] { 0x0F00, 0x2222, 0x00F0, 0x4444 }, // I
        new[] { 0x8E00, 0x6440, 0x0E20, 0x44C0 }, // L
        new[] { 0x2E00, 0x4460, 0x0E80, 0xC440 }, // J
        new[] { 0x6600, 0x6600, 0x6600, 0x6600 }, // O
        new[] { 0x6C00, 0x4620, 0x06C0, 0x8C40 }, // S
        new[] { 0xC600, 0x2640, 0x0C60, 0x4C80 }, // Z
        new[] { 0x4E00, 0x4640, 0x0E40, 0x4C40 }, // T
    };

    private static readonly Color[] Colors =
    {
        Color.FromArgb(40, 224, 224),  // I
        Color.FromArgb(255, 138, 31),  // L
        Color.FromArgb(61, 123, 255),  // J
        Color.FromArgb(255, 196, 0),   // O
        Color.FromArgb(47, 224, 106),  // S
        Color.FromArgb(255, 59, 48),   // Z
        Color.FromArgb(180, 107, 255), // T
    };

    public static readonly Color GarbageColor = Color.FromArgb(106, 111, 128);

    /// <summary>Cells[piece][rotation] lists the (x, y) offsets of the piece's four cells.</summary>
    public static readonly (int X, int Y)[][][] Cells = Masks
        .Select(rotations => rotations
            .Select(mask => Enumerable.Range(0, 16)
                .Where(i => (mask & (1 << (15 - i))) != 0)
                .Select(i => (i % 4, i / 4))
                .ToArray())
            .ToArray())
        .ToArray();

    public static Color ColorOf(int piece) => Colors[piece];

    /// <summary>The colour of a board cell value (piece number + 1, or Garbage).</summary>
    public static Color ColorOfCell(int cell) => cell == Garbage ? GarbageColor : Colors[cell - 1];
}
