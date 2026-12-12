using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace LastOrders.Bits;

/// <summary>
/// A 64x64 frame the scene is painted into before it goes to the panel: colours as "#rgb",
/// "#rrggbb" or "#rrggbbaa" (the last blends), an offset for screen shake, nested clip boxes and
/// a global alpha. It is an <see cref="IDisplay"/> too, so <see cref="TinyFont"/> writes into it.
/// </summary>
public sealed class Canvas : IDisplay
{
    public const int N = 64;
    private readonly float[] r = new float[N * N], g = new float[N * N], b = new float[N * N];
    private readonly Stack<Rectangle> clips = new();
    private static readonly Dictionary<string, (float R, float G, float B, float A)> Parsed = new();

    public int Ox, Oy;
    public float Alpha = 1;

    public int Width => N;
    public int Height => N;

    public static (float R, float G, float B, float A) Parse(string c)
    {
        lock (Parsed)
        {
            if (Parsed.TryGetValue(c, out var v)) return v;
            var h = c.TrimStart('#');
            if (h.Length == 3) h = string.Concat(h.Select(ch => new string(ch, 2)));
            int Hex(int i) => Convert.ToInt32(h.Substring(i, 2), 16);
            v = (Hex(0) / 255f, Hex(2) / 255f, Hex(4) / 255f, h.Length >= 8 ? Hex(6) / 255f : 1);
            Parsed[c] = v;
            return v;
        }
    }

    public static string Mix(string a, string b, float k)
    {
        k = Math.Clamp(k, 0, 1);
        var (ar, ag, ab, _) = Parse(a);
        var (br, bg, bb, _) = Parse(b);
        int C(float x, float y) => (int)MathF.Round((x + (y - x) * k) * 255);
        return $"#{C(ar, br):x2}{C(ag, bg):x2}{C(ab, bb):x2}";
    }

    public void Clear()
    {
        Array.Clear(r);
        Array.Clear(g);
        Array.Clear(b);
        clips.Clear();
        Ox = Oy = 0;
        Alpha = 1;
    }

    public void PushClip(int x, int y, int w, int h)
    {
        var box = new Rectangle(x + Ox, y + Oy, w, h);
        if (clips.Count > 0) box.Intersect(clips.Peek());
        clips.Push(box);
    }

    public void PopClip() => clips.Pop();

    private static int Rd(float v) => (int)MathF.Floor(v + 0.5f);

    private void Put(int x, int y, float cr, float cg, float cb, float a)
    {
        x += Ox;
        y += Oy;
        if ((uint)x >= N || (uint)y >= N) return;
        if (clips.Count > 0 && !clips.Peek().Contains(x, y)) return;
        var i = y * N + x;
        a *= Alpha;
        if (a >= 1)
        {
            r[i] = cr;
            g[i] = cg;
            b[i] = cb;
        }
        else
        {
            r[i] += (cr - r[i]) * a;
            g[i] += (cg - g[i]) * a;
            b[i] += (cb - b[i]) * a;
        }
    }

    public void P(float x, float y, string c)
    {
        var (cr, cg, cb, a) = Parse(c);
        Put(Rd(x), Rd(y), cr, cg, cb, a);
    }

    public void R(float x, float y, int w, int h, string c)
    {
        var (cr, cg, cb, a) = Parse(c);
        int x0 = Rd(x), y0 = Rd(y);
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++) Put(x0 + i, y0 + j, cr, cg, cb, a);
    }

    /// <summary>Rows of palette letters, '.' clear; <paramref name="flip"/> mirrors it, <paramref name="tint"/> paints every pixel one colour.</summary>
    public void Spr(string[] rows, float x, float y, IReadOnlyDictionary<char, string> pal, bool flip = false, string? tint = null)
    {
        int x0 = Rd(x), y0 = Rd(y);
        for (var j = 0; j < rows.Length; j++)
        {
            var row = rows[j];
            var w = row.Length;
            for (var i = 0; i < w; i++)
            {
                var ch = row[flip ? w - 1 - i : i];
                if (ch == '.' || !pal.TryGetValue(ch, out var c)) continue;
                var (cr, cg, cb, a) = Parse(tint ?? c);
                Put(x0 + i, y0 + j, cr, cg, cb, a);
            }
        }
    }

    /// <summary>3x5 text, first <paramref name="count"/> characters only (for typing out).</summary>
    public void Text(float x, float y, string c, string s, int count = int.MaxValue)
    {
        if (count < s.Length) s = s[..Math.Max(0, count)];
        if (s.Length == 0) return;
        var (cr, cg, cb, _) = Parse(c);
        TinyFont.Draw(this, Rd(x), Rd(y), Color.FromArgb((int)(cr * 255), (int)(cg * 255), (int)(cb * 255)), s);
    }

    public static int TextWidth(string s) => TinyFont.Width(s);

    // ---------- IDisplay, for TinyFont ----------

    public void SetPixel(int x, int y, Color color) => Put(x, y, color.R / 255f, color.G / 255f, color.B / 255f, 1);

    public void Update(int? frameIntervalMs) { }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }

    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        var c = fillColor ?? color;
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++) SetPixel(x + i, y + j, c);
    }

    /// <summary>Sends the frame to the panel and returns its mean brightness, 0..255.</summary>
    public float Flush(IDisplay display)
    {
        double sum = 0;
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
        {
            var i = y * N + x;
            int cr = (int)(Math.Clamp(r[i], 0, 1) * 255), cg = (int)(Math.Clamp(g[i], 0, 1) * 255), cb = (int)(Math.Clamp(b[i], 0, 1) * 255);
            sum += (cr + cg + cb) / 3.0;
            display.SetPixel(x, y, Color.FromArgb(cr, cg, cb));
        }
        return (float)(sum / (N * N));
    }

    public Color Pixel(int x, int y)
    {
        var i = y * N + x;
        return Color.FromArgb((int)(Math.Clamp(r[i], 0, 1) * 255), (int)(Math.Clamp(g[i], 0, 1) * 255), (int)(Math.Clamp(b[i], 0, 1) * 255));
    }
}
