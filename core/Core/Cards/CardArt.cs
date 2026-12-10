using System.Drawing;
using Core.Display;
using Core.Effects;

namespace Core.Cards;

/// <summary>
/// Pixel art for playing cards on the 64x64 panel. A card is 9x13: rank in the top-left corner (so
/// it stays readable when cards overlap, 6 pixels apart or more), a 5x5 suit pip in the lower right.
/// Court cards have a gold face. The rank's colour says red or black even when the pip is covered.
/// Cards can be drawn squashed sideways (for flipping), dimmed, or turned on their side (a doubled
/// blackjack card, say).
/// </summary>
public static class CardArt
{
    public const int Width = 9;
    public const int Height = 13;

    public static readonly Color Face = Color.FromArgb(214, 208, 190);
    public static readonly Color CourtFace = Color.FromArgb(222, 190, 110);
    public static readonly Color Edge = Color.FromArgb(120, 116, 104);
    public static readonly Color Red = Color.FromArgb(214, 26, 36);
    public static readonly Color Black = Color.FromArgb(18, 18, 30);
    public static readonly Color BackFill = Color.FromArgb(120, 20, 34);
    public static readonly Color BackPattern = Color.FromArgb(200, 60, 72);

    private static readonly Dictionary<Suit, string[]> Pips = new()
    {
        [Suit.Hearts] = new[] { ".X.X.", "XXXXX", "XXXXX", ".XXX.", "..X.." },
        [Suit.Diamonds] = new[] { "..X..", ".XXX.", "XXXXX", ".XXX.", "..X.." },
        [Suit.Spades] = new[] { "..X..", ".XXX.", "XXXXX", "..X..", ".XXX." },
        [Suit.Clubs] = new[] { ".XXX.", ".XXX.", "XXXXX", "XXXXX", "..X.." },
    };

    // 3x5 ranks; "10" is squeezed into 5 columns with a one-pixel 1.
    private static readonly Dictionary<string, string> Ranks = new()
    {
        ["A"] = "010101111101101", ["2"] = "111001111100111", ["3"] = "111001111001111", ["4"] = "101101111001001",
        ["5"] = "111100111001111", ["6"] = "111100111101111", ["7"] = "111001001010010", ["8"] = "111101111101111",
        ["9"] = "111101111001111", ["J"] = "001001001101111", ["Q"] = "111101101110011", ["K"] = "101101110101101",
    };

    private static readonly Dictionary<PlayingCard, Color[,]> FaceCache = new();
    private static Color[,]? backCache;

    /// <summary>The card's pixels, [x, y]; Color.Empty is transparent (the rounded corners).</summary>
    public static Color[,] Pixels(PlayingCard card)
    {
        if (FaceCache.TryGetValue(card, out var px)) return px;
        px = Blank(card.IsCourt ? CourtFace : Face);
        var ink = card.IsRed ? Red : Black;
        if (card.Rank == 10)
        {
            for (var y = 0; y < 5; y++) px[1, 1 + y] = ink;
            var zero = "111101101101111";
            for (var i = 0; i < 15; i++)
                if (zero[i] == '1') px[3 + i % 3, 1 + i / 3] = ink;
        }
        else
        {
            var glyph = Ranks[card.Label];
            for (var i = 0; i < 15; i++)
                if (glyph[i] == '1') px[1 + i % 3, 1 + i / 3] = ink;
        }
        var pip = Pips[card.Suit];
        for (var y = 0; y < 5; y++)
        for (var x = 0; x < 5; x++)
            if (pip[y][x] == 'X') px[3 + x, 6 + y] = ink;
        FaceCache[card] = px;
        return px;
    }

    /// <summary>The back: a red lattice inside a pale border.</summary>
    public static Color[,] BackPixels()
    {
        if (backCache != null) return backCache;
        var px = Blank(Face);
        for (var y = 1; y < Height - 1; y++)
        for (var x = 1; x < Width - 1; x++)
        {
            var edge = x == 1 || y == 1 || x == Width - 2 || y == Height - 2;
            px[x, y] = edge ? BackFill : (x + y) % 4 == 0 || (x - y + 40) % 4 == 0 ? BackPattern : BackFill;
        }
        return backCache = px;
    }

    private static Color[,] Blank(Color fill)
    {
        var px = new Color[Width, Height];
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var corner = (x == 0 || x == Width - 1) && (y == 0 || y == Height - 1);
            if (corner) continue;
            px[x, y] = x == 0 || y == 0 || x == Width - 1 || y == Height - 1 ? Edge : fill;
        }
        return px;
    }

    /// <summary>
    /// Draws a card with its top-left at (x, y). <paramref name="squash"/> (0..1) narrows it about its
    /// middle, as it turns over; <paramref name="dim"/> darkens it; <paramref name="glint"/>, if
    /// non-negative, is a diagonal of light sweeping across it.
    /// </summary>
    public static void Draw(IDisplay d, int x, int y, PlayingCard? card, bool faceUp = true, float squash = 1,
        float dim = 1, int glint = -1, Color? tint = null)
    {
        var px = faceUp && card != null ? Pixels(card.Value) : BackPixels();
        var w = Math.Max(1, (int)MathF.Round(Width * Math.Clamp(squash, 0, 1)));
        var left = x + (Width - w) / 2;
        for (var c = 0; c < w; c++)
        {
            var sx = w == Width ? c : Math.Min(Width - 1, c * Width / w);
            for (var sy = 0; sy < Height; sy++)
            {
                var color = px[sx, sy];
                if (color.IsEmpty) continue;
                if (glint >= 0 && Math.Abs(sx + sy - glint) <= 1) color = Lighten(color, sx + sy == glint ? 0.7f : 0.35f);
                if (tint != null) color = Blend(color, tint.Value, 0.55f);
                if (dim < 1) color = ColorFx.Dim(color, dim);
                Put(d, left + c, y + sy, color);
            }
        }
    }

    /// <summary>Turning over: the back narrows to a line, then the face widens. Progress 0..1.</summary>
    public static void DrawFlip(IDisplay d, int x, int y, PlayingCard card, float progress, float dim = 1)
    {
        progress = Math.Clamp(progress, 0, 1);
        if (progress < 0.5f) Draw(d, x, y, card, faceUp: false, squash: 1 - progress * 2, dim: dim);
        else Draw(d, x, y, card, faceUp: true, squash: progress * 2 - 1, dim: dim);
    }

    /// <summary>The card on its side, 13 wide and 9 tall, top-left at (x, y): rank at the bottom left.</summary>
    public static void DrawSideways(IDisplay d, int x, int y, PlayingCard? card, bool faceUp = true, float dim = 1,
        Color? tint = null)
    {
        var px = faceUp && card != null ? Pixels(card.Value) : BackPixels();
        for (var sx = 0; sx < Width; sx++)
        for (var sy = 0; sy < Height; sy++)
        {
            var color = px[sx, sy];
            if (color.IsEmpty) continue;
            if (tint != null) color = Blend(color, tint.Value, 0.55f);
            if (dim < 1) color = ColorFx.Dim(color, dim);
            // Turned a quarter clockwise: the card's left edge becomes its top.
            Put(d, x + (Height - 1 - sy), y + sx, color);
        }
    }

    public static Color Lighten(Color c, float amount) => Color.FromArgb(
        c.R + (int)((255 - c.R) * amount), c.G + (int)((255 - c.G) * amount), c.B + (int)((255 - c.B) * amount));

    public static Color Blend(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    private static void Put(IDisplay d, int x, int y, Color color)
    {
        if (x >= 0 && y >= 0 && x < d.Width && y < d.Height) d.SetPixel(x, y, color);
    }
}

/// <summary>
/// Casino chips seen from the side, stacked. Each chip is 5x2: a body row and a rim row with white
/// edge spots. Amounts break into 100s (black), 50s (orange), 25s (green) and 5s (red); a stack
/// taller than <see cref="MaxStack"/> spills into a second stack beside it.
/// </summary>
public static class Chips
{
    public const int MaxStack = 6;

    public static readonly (int Value, Color Color)[] Denominations =
    {
        (500, Color.FromArgb(150, 60, 210)),
        (100, Color.FromArgb(70, 70, 80)),
        (50, Color.FromArgb(240, 130, 20)),
        (25, Color.FromArgb(30, 170, 70)),
        (5, Color.FromArgb(210, 30, 40)),
        (1, Color.FromArgb(200, 200, 205)),
    };

    /// <summary>The chips that make up an amount, biggest first.</summary>
    public static List<Color> Break(int amount)
    {
        var list = new List<Color>();
        foreach (var (value, color) in Denominations)
            while (amount >= value && list.Count < MaxStack * 3)
            {
                list.Add(color);
                amount -= value;
            }
        return list;
    }

    /// <summary>The colour of the biggest chip in an amount (for flying chips).</summary>
    public static Color Top(int amount) => Denominations.FirstOrDefault(d => amount >= d.Value).Color is var c && !c.IsEmpty
        ? c : Denominations[^1].Color;

    /// <summary>
    /// Draws the stacks for <paramref name="amount"/> with the bottom chip's top-left at (x, bottom - 1).
    /// Returns the width drawn.
    /// </summary>
    public static int DrawStack(IDisplay d, int x, int bottom, int amount, float dim = 1)
    {
        var chips = Break(amount);
        var stacks = (chips.Count + MaxStack - 1) / MaxStack;
        for (var i = 0; i < chips.Count; i++)
        {
            var sx = x + i / MaxStack * 6;
            var sy = bottom - 2 * (i % MaxStack) - 2;
            DrawChip(d, sx, sy, chips[i], dim);
        }
        return stacks == 0 ? 0 : stacks * 6 - 1;
    }

    public static void DrawChip(IDisplay d, int x, int y, Color color, float dim = 1)
    {
        var body = ColorFx.Dim(CardArt.Lighten(color, 0.15f), dim);
        var rim = ColorFx.Dim(color, 0.75f * dim);
        var spot = ColorFx.Dim(Color.FromArgb(230, 230, 230), dim);
        for (var i = 0; i < 5; i++)
        {
            Put(d, x + i, y, body);
            Put(d, x + i, y + 1, i is 1 or 3 ? spot : rim);
        }
    }

    private static void Put(IDisplay d, int x, int y, Color color)
    {
        if (x >= 0 && y >= 0 && x < d.Width && y < d.Height) d.SetPixel(x, y, color);
    }
}
