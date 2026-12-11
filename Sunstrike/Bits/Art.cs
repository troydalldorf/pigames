using System.Drawing;

namespace Sunstrike.Bits;

/// <summary>A small picture from rows of characters, each character a colour from its palette ('.' is see-through).</summary>
public sealed class Sprite
{
    public readonly int W, H;
    public readonly Color?[] Pixels;
    /// <summary>Characters whose colour the caller picks each frame (flames, blinking lights).</summary>
    public readonly char[] Codes;

    public Sprite(string[] rows, Dictionary<char, Color> palette)
    {
        H = rows.Length;
        W = rows[0].Length;
        Pixels = new Color?[W * H];
        Codes = new char[W * H];
        for (var y = 0; y < H; y++)
        {
            if (rows[y].Length != W) throw new ArgumentException($"sprite row {y} is {rows[y].Length} wide, not {W}: \"{rows[y]}\"");
            for (var x = 0; x < W; x++)
            {
                var ch = rows[y][x];
                Codes[y * W + x] = ch;
                if (ch == '.') continue;
                if (!palette.TryGetValue(ch, out var c)) throw new ArgumentException($"sprite has no colour for '{ch}'");
                Pixels[y * W + x] = c;
            }
        }
    }
}

public static class Art
{
    public static Color Rgb(int r, int g, int b) => Color.FromArgb(r, g, b);

    // Codes 'f' and 'F' are flame, 'B' a blinking light: the view swaps their colours as it draws.

    /// <summary>The player's jet from behind: twin fins, swept wings, two engines.</summary>
    public static readonly Sprite Jet = new(new[]
    {
        "......d...d......",
        "......dgcgd......",
        "...ggggggggggg...",
        "ggggggglllggggggg",
        ".hhhhhggggghhhhh.",
        "......kk.kk......",
        "......ff.ff......",
        ".......F.F.......",
    }, new()
    {
        ['d'] = Rgb(150, 160, 182), ['g'] = Rgb(186, 192, 208), ['c'] = Rgb(110, 210, 255), ['l'] = Rgb(240, 244, 255),
        ['h'] = Rgb(98, 104, 124), ['k'] = Rgb(46, 46, 58), ['f'] = Rgb(255, 150, 40), ['F'] = Rgb(255, 220, 90),
    });

    /// <summary>An enemy fighter coming head-on. Enemies are cyan: it's the one colour the sunset hasn't got.</summary>
    public static readonly Sprite Fighter = new(new[]
    {
        "......r......",
        ".....ryr.....",
        "rrrrrrLrrrrrr",
        ".ddrrrrrrrdd.",
        "....k...k....",
    }, new()
    {
        ['r'] = Rgb(50, 205, 235), ['L'] = Rgb(190, 250, 255), ['d'] = Rgb(20, 110, 150), ['y'] = Rgb(255, 230, 120), ['k'] = Rgb(8, 30, 44),
    });

    /// <summary>An enemy fighter seen from behind, afterburners lit, as it overtakes.</summary>
    public static readonly Sprite Chaser = new(new[]
    {
        "......r......",
        ".....rdr.....",
        "rrrrrrrrrrrrr",
        ".ddrrrrrrrdd.",
        ".....f.f.....",
    }, new()
    {
        ['r'] = Rgb(50, 205, 235), ['d'] = Rgb(20, 110, 150), ['f'] = Rgb(255, 150, 40),
    });

    /// <summary>A gunboat on the sea.</summary>
    public static readonly Sprite Boat = new(new[]
    {
        ".....k.....",
        "....sss....",
        "..ssssssB..",
        "hhhhhhhhhhh",
        ".hhhhhhhhh.",
    }, new()
    {
        ['k'] = Rgb(200, 200, 212), ['s'] = Rgb(140, 142, 156), ['B'] = Rgb(255, 200, 90), ['h'] = Rgb(66, 68, 82),
    });

    /// <summary>The boss: a heavy four-engined bomber, seen from behind and below.</summary>
    public static readonly Sprite Bomber = new(new[]
    {
        "............t............",
        "...........ttt...........",
        ".........bbbbbbb.........",
        "bbbbbbbbbbbbbbbbbbbbbbbbb",
        ".dddddddddbbBbbddddddddd.",
        "...ee.ee.........ee.ee...",
        "...ff.ff.........ff.ff...",
    }, new()
    {
        ['t'] = Rgb(74, 80, 68), ['b'] = Rgb(100, 106, 88), ['d'] = Rgb(56, 60, 50), ['B'] = Rgb(255, 70, 50),
        ['e'] = Rgb(30, 30, 30), ['f'] = Rgb(255, 170, 60),
    });

    /// <summary>The tanker, from behind and below, boom down.</summary>
    public static readonly Sprite Tanker = new(new[]
    {
        "..........t..........",
        ".........ttt.........",
        "sssssssssssssssssssss",
        ".hhhhhhhsssssshhhhhh.",
        "......e..sss..e......",
        "..........b..........",
        "..........B..........",
    }, new()
    {
        ['t'] = Rgb(140, 146, 160), ['s'] = Rgb(176, 182, 196), ['h'] = Rgb(100, 104, 118), ['e'] = Rgb(40, 40, 50),
        ['b'] = Rgb(120, 120, 130), ['B'] = Rgb(120, 255, 140),
    });

    /// <summary>Sea stacks, lit orange on one side by the low sun.</summary>
    public static readonly Sprite[] Rocks =
    {
        new(new[]
        {
            ".....rrrr......",
            "...rrRRrrrr....",
            "..rrRRrrrrrrr..",
            ".rrRrrrrrrrrrr.",
            "rrrrrrrrrrrrrrr",
            "www.wwwwwww.www",
        }, RockColours),
        new(new[]
        {
            "...rr....",
            "..rRrr...",
            "..rRrrr..",
            ".rRrrrr..",
            ".rRrrrrr.",
            "rrrrrrrrr",
            "wwwwwwwww",
        }, RockColours),
    };

    private static Dictionary<char, Color> RockColours => new()
    {
        ['r'] = Rgb(44, 28, 50), ['R'] = Rgb(130, 64, 58), ['w'] = Rgb(96, 92, 126),
    };

    /// <summary>The carrier's island, standing on the right of the deck.</summary>
    public static readonly Sprite Island = new(new[]
    {
        "..B..",
        "..k..",
        ".sss.",
        ".sws.",
        ".sss.",
        "sssss",
        "sssss",
        "sssss",
    }, new()
    {
        ['B'] = Rgb(255, 60, 60), ['k'] = Rgb(150, 150, 162), ['s'] = Rgb(86, 88, 100), ['w'] = Rgb(255, 200, 100),
    });
}
