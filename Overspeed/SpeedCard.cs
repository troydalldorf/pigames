using System.Drawing;
using Core.Cards;
using Core.Display;
using Core.Effects;

namespace Overspeed;

public enum ChaosKind { None, Bomb, Freeze, Wild, Flip }

/// <summary>
/// A card in Overspeed: an ordinary playing card (rank 1 = ace to 13 = king), a chaos card, or junk.
/// Suits don't matter to the rules; only colour, for the art.
/// </summary>
public readonly record struct SpeedCard(int Rank, Suit Suit, ChaosKind Chaos = ChaosKind.None, bool IsJunk = false)
{
    public static readonly SpeedCard Junk = new(0, Suit.Spades, IsJunk: true);
    public static SpeedCard Of(ChaosKind kind) => new(0, Suit.Spades, kind);
    public static SpeedCard Of(PlayingCard card) => new(card.Rank, card.Suit);
    public static SpeedCard Parse(string text) => Of(PlayingCard.Parse(text));

    public bool IsChaos => Chaos != ChaosKind.None;
    public bool IsPlain => !IsJunk && !IsChaos;
    public bool IsRed => Suit is Suit.Hearts or Suit.Diamonds;

    public override string ToString() => IsJunk ? "JUNK" : IsChaos ? Chaos.ToString().ToUpperInvariant() : new PlayingCard(Rank, Suit).ToString();
}

/// <summary>
/// Overspeed's own 9x13 card art. Unlike <see cref="CardArt"/>, each card is the same turned round:
/// the rank in the top-left corner and again, upside down, in the bottom-right, with a small pip
/// beside each. Both players read the centre piles from opposite ends of the box, so every card
/// must read the right way up from either end. Colours are CardArt's.
/// </summary>
public static class SpeedArt
{
    public const int Width = CardArt.Width;
    public const int Height = CardArt.Height;

    public static readonly Color ChaosFace = Color.FromArgb(34, 26, 40);
    public static readonly Color JunkFace = Color.FromArgb(92, 90, 86);
    public static readonly Color JunkHatch = Color.FromArgb(56, 54, 52);

    private static readonly Dictionary<int, string> Ranks = new()
    {
        [1] = "010101111101101", [2] = "111001111100111", [3] = "111001111001111", [4] = "101101111001001",
        [5] = "111100111001111", [6] = "111100111101111", [7] = "111001001010010", [8] = "111101111101111",
        [9] = "111101111001111", [11] = "001001001101111", [12] = "111101101110011", [13] = "101101110101101",
    };

    private const string Zero = "111101101101111";

    private static readonly Dictionary<Suit, string[]> Pips = new()
    {
        [Suit.Hearts] = new[] { "X.X", "XXX", ".X." },
        [Suit.Diamonds] = new[] { ".X.", "XXX", ".X." },
        [Suit.Spades] = new[] { ".X.", "XXX", "X.X" },
        [Suit.Clubs] = new[] { "XXX", "XXX", ".X." },
    };

    /// <summary>5x5 chaos glyphs and their colours (Wild is a rainbow, one colour per row).</summary>
    public static readonly Dictionary<ChaosKind, (string[] Glyph, Color Color)> ChaosArt = new()
    {
        [ChaosKind.Bomb] = (new[] { "...X.", "..X..", ".XXX.", "XXXXX", ".XXX." }, Color.FromArgb(255, 120, 30)),
        [ChaosKind.Freeze] = (new[] { "X.X.X", ".XXX.", "XXXXX", ".XXX.", "X.X.X" }, Color.FromArgb(90, 220, 255)),
        [ChaosKind.Wild] = (new[] { "..X..", ".XXX.", "XXXXX", ".XXX.", "..X.." }, Color.FromArgb(240, 240, 240)),
        [ChaosKind.Flip] = (new[] { ".X...", "XXXXX", ".X.X.", "XXXXX", "...X." }, Color.FromArgb(220, 60, 200)),
    };

    public static readonly Color[] Rainbow =
    {
        Color.FromArgb(230, 40, 40), Color.FromArgb(240, 150, 20), Color.FromArgb(230, 220, 40),
        Color.FromArgb(50, 200, 60), Color.FromArgb(40, 120, 240),
    };

    /// <summary>Draws a card face up with its top-left at (x, y). Squash (0..1) narrows it about its middle.</summary>
    public static void Draw(IDisplay d, int x, int y, SpeedCard c, float dim = 1, float squash = 1)
    {
        var w = Math.Max(1, (int)MathF.Round(Width * Math.Clamp(squash, 0, 1)));
        if (w < Width)
        {
            // Mid-turn: just the edge-on card, a narrowing strip of face.
            var left = x + (Width - w) / 2;
            for (var i = 0; i < w; i++)
            for (var j = 0; j < Height; j++)
                Put(d, left + i, y + j, i == 0 || i == w - 1 || j == 0 || j == Height - 1 ? CardArt.Edge : CardArt.Face, dim);
            return;
        }

        var face = c.IsJunk ? JunkFace : c.IsChaos ? ChaosFace : c.Rank >= 11 ? CardArt.CourtFace : CardArt.Face;
        for (var i = 0; i < Width; i++)
        for (var j = 0; j < Height; j++)
        {
            if ((i == 0 || i == Width - 1) && (j == 0 || j == Height - 1)) continue;
            var col = i == 0 || i == Width - 1 || j == 0 || j == Height - 1 ? CardArt.Edge : face;
            if (c.IsJunk && i > 0 && i < Width - 1 && j > 0 && j < Height - 1 && (i + j) % 3 == 0) col = JunkHatch;
            Put(d, x + i, y + j, col, dim);
        }
        if (c.IsJunk) return;

        if (c.IsChaos)
        {
            var (glyph, color) = ChaosArt[c.Chaos];
            for (var j = 0; j < 5; j++)
            for (var i = 0; i < 5; i++)
                if (glyph[j][i] == 'X')
                    Put(d, x + 2 + i, y + 4 + j, c.Chaos == ChaosKind.Wild ? Rainbow[j] : color, dim);
            return;
        }

        var ink = c.IsRed ? CardArt.Red : CardArt.Black;
        if (c.Rank == 10)
        {
            // A one-pixel 1 and a 0, top-left and turned round bottom-right; no room for pips.
            for (var j = 0; j < 5; j++)
            {
                Put(d, x + 1, y + 1 + j, ink, dim);
                Put(d, x + 7, y + 7 + j, ink, dim);
            }
            Glyph(d, x, y, Zero, 3, 1, false, ink, dim);
            Glyph(d, x, y, Zero, 3, 7, true, ink, dim);
            return;
        }
        var g = Ranks[c.Rank];
        Glyph(d, x, y, g, 1, 1, false, ink, dim);
        Glyph(d, x, y, g, 5, 7, true, ink, dim);
        var pip = Pips[c.Suit];
        for (var j = 0; j < 3; j++)
        for (var i = 0; i < 3; i++)
            if (pip[j][i] == 'X')
            {
                Put(d, x + 5 + i, y + 2 + j, ink, dim);
                Put(d, x + 3 - i, y + 10 - j, ink, dim);
            }
    }

    /// <summary>Face down: CardArt's back.</summary>
    public static void DrawBack(IDisplay d, int x, int y, float dim = 1, float squash = 1) =>
        CardArt.Draw(d, x, y, null, faceUp: false, squash: squash, dim: dim);

    private static void Glyph(IDisplay d, int x, int y, string g, int ox, int oy, bool turned, Color ink, float dim)
    {
        for (var k = 0; k < 15; k++)
        {
            if (g[k] != '1') continue;
            int gx = k % 3, gy = k / 3;
            if (turned) { gx = 2 - gx; gy = 4 - gy; }
            Put(d, x + ox + gx, y + oy + gy, ink, dim);
        }
    }

    private static void Put(IDisplay d, int x, int y, Color c, float dim)
    {
        if (x < 0 || y < 0 || x >= d.Width || y >= d.Height) return;
        d.SetPixel(x, y, dim < 1 ? ColorFx.Dim(c, dim) : c);
    }
}
