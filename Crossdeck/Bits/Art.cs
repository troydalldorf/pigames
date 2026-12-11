using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace Crossdeck.Bits;

/// <summary>A colour as three floats (0-255 each, may go over while light is added up).</summary>
public readonly record struct Col(float R, float G, float B)
{
    public static Col Hex(string h) => new(Convert.ToInt32(h.Substring(1, 2), 16), Convert.ToInt32(h.Substring(3, 2), 16), Convert.ToInt32(h.Substring(5, 2), 16));
    public static readonly Col Black = new(0, 0, 0);
    public Col this[float k] => new(R * k, G * k, B * k);
    public static Col Mix(Col a, Col b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return new Col(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
    }
    public Color ToColor() => Color.FromArgb(C(R), C(G), C(B));
    private static int C(float v) => v <= 0 ? 0 : v >= 255 ? 255 : (int)v;
}

/// <summary>
/// The frame as light, drawn in a seat's own frame: with flip on, (x, y) is turned 180° so the far
/// seat reads it the right way up. Set paints a pixel; Add adds light, so glows that overlap brighten.
/// </summary>
public sealed class Canvas
{
    public readonly float[] Px = new float[64 * 64 * 3];
    private readonly Pen pen;

    public Canvas() => pen = new Pen(this);

    public void Clear() => Array.Clear(Px);

    public void Set(float x, float y, Col c, bool f = false, float k = 1)
    {
        int ix = (int)MathF.Round(x), iy = (int)MathF.Round(y);
        if (f) { ix = 63 - ix; iy = 63 - iy; }
        if ((uint)ix >= 64 || (uint)iy >= 64) return;
        var i = (iy * 64 + ix) * 3;
        Px[i] = c.R * k; Px[i + 1] = c.G * k; Px[i + 2] = c.B * k;
    }

    public void Add(float x, float y, Col c, float a, bool f = false)
    {
        if (a <= 0) return;
        int ix = (int)MathF.Round(x), iy = (int)MathF.Round(y);
        if (f) { ix = 63 - ix; iy = 63 - iy; }
        if ((uint)ix >= 64 || (uint)iy >= 64) return;
        var i = (iy * 64 + ix) * 3;
        Px[i] += c.R * a; Px[i + 1] += c.G * a; Px[i + 2] += c.B * a;
    }

    public void Rect(int x, int y, int w, int h, Col c, bool f = false, float k = 1)
    {
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++) Set(x + i, y + j, c, f, k);
    }

    public void Box(int x, int y, int w, int h, Col c, bool f = false, float k = 1)
    {
        for (var i = 0; i < w; i++) { Set(x + i, y, c, f, k); Set(x + i, y + h - 1, c, f, k); }
        for (var j = 1; j < h - 1; j++) { Set(x, y + j, c, f, k); Set(x + w - 1, y + j, c, f, k); }
    }

    public void Line(float x0, float y0, float x1, float y1, Col c, float k, bool dotted = false)
    {
        var n = (int)MathF.Max(MathF.Abs(x1 - x0), MathF.Abs(y1 - y0));
        for (var i = 0; i <= n; i++)
        {
            if (dotted && i % 2 == 1) continue;
            var t = n == 0 ? 0 : i / (float)n;
            Set(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, c, false, k);
        }
    }

    public void Text(int x, int y, string s, Col c, bool f = false, float k = 1, int scale = 1)
    {
        pen.Flip = f;
        pen.K = k;
        TinyFont.Draw(pen, x, y, c.ToColor(), s, scale);
    }

    public static int TextW(string s) => TinyFont.Width(s);

    /// <summary>Text centred on x.</summary>
    public void TextC(int cx, int y, string s, Col c, bool f = false, float k = 1, int scale = 1) =>
        Text(cx - TinyFont.Width(s, scale) / 2, y, s, c, f, k, scale);

    public void Icon(int x, int y, string name, Col c, bool f = false, float k = 1, int z = 1)
    {
        if (!Art.Icons.TryGetValue(name, out var rows)) return;
        for (var j = 0; j < 5; j++)
        for (var i = 0; i < 5; i++)
            if (rows[j][i] == 'X')
                for (var a = 0; a < z; a++)
                for (var b = 0; b < z; b++) Set(x + i * z + a, y + j * z + b, c, f, k);
    }

    public void Sprite(int x, int y, string[] rows, Dictionary<char, Col> pal, bool f = false, float k = 1, Col? tint = null, float tintK = 0)
    {
        for (var j = 0; j < rows.Length; j++)
        for (var i = 0; i < rows[j].Length; i++)
            if (pal.TryGetValue(rows[j][i], out var c))
                Set(x + i, y + j, tint is { } t ? Col.Mix(c, t, tintK) : c, f, k);
    }

    private sealed class Pen : IDisplay
    {
        private readonly Canvas c;
        public bool Flip;
        public float K = 1;
        public Pen(Canvas c) => this.c = c;
        public int Width => 64;
        public int Height => 64;
        public void Clear() { }
        public void Update(int? frameIntervalMs) { }
        public void SetPixel(int x, int y, Color color) => c.Set(x, y, new Col(color.R, color.G, color.B), Flip, K);
        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => SetPixel(x, y, color);
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) => SetPixel(x0, y0, color);
        public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) => SetPixel(x, y, color);
    }
}

public static class Art
{
    public static readonly Col Ember = Col.Hex("#ff6a3a"), Warden = Col.Hex("#2fd8c4"), Gold = Col.Hex("#ffc83a"),
        Red = Col.Hex("#ff3646"), Blue = Col.Hex("#4f9bff"), White = Col.Hex("#f2f4ff"), Dim = Col.Hex("#26323a"),
        Hp = Col.Hex("#ff3a4a"), Orange = Col.Hex("#ff8a20"), Grey = Col.Hex("#7a8a94"), Purple = Col.Hex("#b060ff"),
        Green = Col.Hex("#60e070");

    public static Col Seat(int s) => s == 0 ? Ember : Warden;

    public static Col KindCol(Kind k) => k switch { Kind.Attack => Red, Kind.Block => Blue, _ => Gold };

    public static readonly Dictionary<string, string[]> Icons = new()
    {
        ["sword"] = new[] { "....X", "...X.", "X.X..", ".X...", "X.X.." },
        ["swords"] = new[] { "X...X", ".X.X.", "..X..", ".X.X.", "X...X" },
        ["shield"] = new[] { "XXXXX", "XXXXX", "XXXXX", ".XXX.", "..X.." },
        ["flame"] = new[] { "..X..", ".XX..", ".XXX.", "XXXXX", ".XXX." },
        ["heart"] = new[] { ".X.X.", "XXXXX", "XXXXX", ".XXX.", "..X.." },
        ["target"] = new[] { ".XXX.", "X...X", "X.X.X", "X...X", ".XXX." },
        ["arrow"] = new[] { "..X..", ".XXX.", "X.X.X", "..X..", "..X.." },
        ["bolt"] = new[] { "...X.", "..X..", ".XXX.", "..X..", ".X..." },
        ["skull"] = new[] { ".XXX.", "X.X.X", "XXXXX", ".XXX.", ".X.X." },
        ["bash"] = new[] { "XXX..", "XXXX.", "XXXXX", "XXXX.", "XXX.." },
        ["taunt"] = new[] { "X...X", ".X.X.", ".....", ".XXX.", "X...X" },
        ["coin"] = new[] { ".XXX.", "XX.XX", "X.X.X", "XX.XX", ".XXX." },
        ["q"] = new[] { ".XXX.", "X...X", "..XX.", ".....", "..X.." },
        ["rest"] = new[] { ".X.X.", "..X..", ".XXX.", "XXXXX", "X...X" },
        ["blast"] = new[] { "X.X.X", ".XXX.", "XXXXX", ".XXX.", "X.X.X" },
        ["embers"] = new[] { "X..X.", "..X.X", ".X...", "X..X.", ".X..X" },
        ["dart"] = new[] { ".....", "X....", ".XXXX", "X....", "....." },
        ["boom"] = new[] { ".X.X.", "X.X.X", ".XXX.", "X.X.X", ".X.X." },
        ["wave"] = new[] { ".....", "X.X.X", ".X.X.", "X.X.X", "....." },
        ["wall"] = new[] { "XX.XX", "XXXXX", "X.XX.", "XXXXX", "XX.XX" },
        ["spikes"] = new[] { "..X..", "X.X.X", ".XXX.", "X.X.X", "..X.." },
        ["anchor"] = new[] { "..X..", ".XXX.", "..X..", "X.X.X", ".XXX." },
        ["cards"] = new[] { ".XXXX", ".X..X", "XXXXX", "X..X.", "XXXX." },
        ["link"] = new[] { ".....", "XX.XX", "X.X.X", "XX.XX", "....." },
        ["bell"] = new[] { "..X..", ".XXX.", ".XXX.", "XXXXX", "..X.." },
        ["lamp"] = new[] { ".XXX.", "X.X.X", ".XXX.", "..X..", ".XXX." },
        ["flask"] = new[] { ".XXX.", "..X..", ".XXX.", "XXXXX", "XXXXX" },
        ["up"] = new[] { "..X..", ".XXX.", "XXXXX", "..X..", "..X.." },
        ["drop"] = new[] { "..X..", "..X..", ".XXX.", "XXXXX", ".XXX." },
        ["plus"] = new[] { "..X..", "..X..", "XXXXX", "..X..", "..X.." },
        ["melt"] = new[] { "X.X.X", "X.X.X", ".....", "XXXXX", ".XXX." },
        ["anvil"] = new[] { "XXXXX", ".XXX.", "..X..", ".XXX.", "XXXXX" },
        ["x"] = new[] { "X...X", ".X.X.", "..X..", ".X.X.", "X...X" },
    };

    public static readonly string[][] HeroSprite =
    {
        new[] { ".o..o.", ".oOOo.", "oOskOo", ".ssss.", ".rrrr.", "r.rr.r" },
        new[] { ".tttt.", "tTTTTt", "TwkkwT", ".ssss.", "TTTTTT", "T.TT.T" },
    };

    public static readonly Dictionary<char, Col>[] HeroPal =
    {
        new() { ['o'] = Col.Hex("#c23a10"), ['O'] = Ember, ['s'] = Col.Hex("#f0c29a"), ['k'] = Col.Hex("#2a0a00"), ['r'] = Col.Hex("#9a2a20") },
        new() { ['t'] = Col.Hex("#1a8f82"), ['T'] = Warden, ['w'] = Col.Hex("#b0fff4"), ['k'] = Col.Hex("#052522"), ['s'] = Col.Hex("#e2b48c") },
    };

    private static readonly Dictionary<string, Dictionary<char, Col>> pals = new();

    public static Dictionary<char, Col> PalOf(MonsterDef d)
    {
        if (!pals.TryGetValue(d.Id, out var p))
            pals[d.Id] = p = d.Pal.ToDictionary(kv => kv.Key, kv => Col.Hex(kv.Value));
        return p;
    }

    public static readonly string[] BossIcon = { ".XXXXX.", "XX.X.XX", "XXXXXXX", "X.XXX.X", "XXXXXXX", ".X.X.X.", ".X.X.X." };

    public static string RoomIcon(Room r) => r switch
    {
        Room.Fight => "sword",
        Room.Elite => "skull",
        Room.Rest => "rest",
        Room.Shop => "coin",
        Room.Event => "q",
        _ => "skull",
    };

    public static Col RoomCol(Room r) => r switch
    {
        Room.Fight => White,
        Room.Elite => Red,
        Room.Rest => Orange,
        Room.Shop => Gold,
        Room.Event => Gold,
        _ => Red,
    };
}
