using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace Tinmarch.Bits;

/// <summary>Names, colours, 5×5 icons and one-line descriptions of the jobs.</summary>
public static class Look
{
    public sealed record JobInfo(string Name, Color Colour, string[] Glyph, string Line);

    public static readonly JobInfo[] Jobs =
    {
        new("BLOCK", Color.FromArgb(255, 90, 77), new[] { "..#..", "#####", "..#..", ".#.#.", ".#.#." }, "TURNS THE CROWD"),
        new("DIG", Color.FromArgb(217, 154, 82), new[] { "..#..", "..#..", "#.#.#", ".###.", "..#.." }, "DIGS DOWN"),
        new("RAM", Color.FromArgb(255, 159, 28), new[] { "..#..", "...#.", "#####", "...#.", "..#.." }, "DIGS SIDEWAYS"),
        new("STAIR", Color.FromArgb(244, 213, 141), new[] { "...##", "...#.", ".##..", ".#...", "##..." }, "12 STEPS UP"),
        new("BROLLY", Color.FromArgb(255, 95, 216), new[] { ".###.", "#####", "..#..", "..#..", ".##.." }, "SAFE LONG FALLS"),
        new("CLIMB", Color.FromArgb(94, 227, 106), new[] { "#...#", "#####", "#...#", "#####", "#...#" }, "WALKS UP WALLS"),
        new("POP", Color.FromArgb(255, 225, 77), new[] { "...#.", "..#..", ".###.", "#####", ".###." }, "3 SEC THEN BOOM"),
    };

    public static readonly string[] EndGlyph = { "#....", "####.", "#####", "#....", "#...." };
    public static readonly Color EndColour = Color.FromArgb(200, 200, 210);

    public static JobInfo Of(Job j) => Jobs[(int)j];

    public static readonly Color Black = Color.Black, White = Color.White;
    public static readonly Color Body = Color.FromArgb(255, 59, 48), Legs = Color.FromArgb(47, 107, 255), Hat = Color.FromArgb(255, 204, 51);
    public static readonly Color Key = Color.FromArgb(201, 162, 39), Canopy = Color.FromArgb(255, 95, 216), Handle = Color.FromArgb(170, 170, 170);
    public static readonly Color Refused = Color.FromArgb(255, 32, 32);
    public static readonly Color[] CursorColour = { Color.White, Color.FromArgb(255, 154, 60) };
    public static readonly Color[] GroupColour = { Color.FromArgb(95, 242, 255), Color.FromArgb(255, 207, 138) };
    public static readonly Color[] GroupDim = { Color.FromArgb(26, 169, 184), Color.FromArgb(170, 120, 60) };
    public static readonly Color Gold = Color.FromArgb(240, 192, 76), Green = Color.FromArgb(94, 227, 106), Dim = Color.FromArgb(150, 150, 160);

    private static readonly Color[] DirtShades = { Color.FromArgb(122, 74, 36), Color.FromArgb(107, 63, 31), Color.FromArgb(134, 83, 42) };
    private static readonly Color GrassA = Color.FromArgb(79, 154, 58), GrassB = Color.FromArgb(63, 133, 48);
    private static readonly Color Steel = Color.FromArgb(75, 90, 112), Rivet = Color.FromArgb(159, 176, 198), Plank = Color.FromArgb(224, 170, 92);

    private static uint Hash(int x, int y) => (uint)(x * 73856093 ^ y * 19349663);

    public static Color Terrain(World w, int x, int y, int tick)
    {
        switch (w.At(x, y))
        {
            case Cell.Dirt:
                if (y > 0 && w.At(x, y - 1) == Cell.Air) return Hash(x, y) % 3 == 0 ? GrassB : GrassA;
                return DirtShades[Hash(x, y) % 3];
            case Cell.Steel:
                return x % 4 == 1 && y % 4 == 1 ? Rivet : Steel;
            case Cell.Plank:
                return Plank;
            case Cell.Lava:
                var s = (Math.Sin(tick * 0.15 + x * 0.7 + y * 0.9) + 1) / 2;
                if (y > 0 && w.At(x, y - 1) != Cell.Lava && s > 0.8) return Color.FromArgb(255, 240, 160);
                return Mix(Color.FromArgb(255, 70, 0), Color.FromArgb(255, 180, 0), s);
            default:
                return Black;
        }
    }

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    public static Color Scale(Color c, double f)
    {
        f = Math.Clamp(f, 0, 1);
        return Color.FromArgb((int)(c.R * f), (int)(c.G * f), (int)(c.B * f));
    }

    public static void Glyph(IDisplay d, string[] g, int x, int y, Color c)
    {
        for (var j = 0; j < g.Length; j++)
        for (var i = 0; i < g[j].Length; i++)
            if (g[j][i] == '#') d.SetPixel(x + i, y + j, c);
    }

    public static void Centre(IDisplay d, string text, int y, Color c, int left = 0, int width = 64) =>
        TinyFont.Draw(d, left + (width - TinyFont.Width(text)) / 2, y, c, text);
}

/// <summary>
/// Draws a level through a 64-wide window: terrain, hatches, the door, walkers with each player's
/// selection marks, sparks and shockwaves. On a night-shift level the terrain shows only where it's lit.
/// </summary>
public sealed class View
{
    public const int Rows = World.H;
    public double CamX;
    private readonly float[] light = new float[64 * Rows];

    public int Left => (int)Math.Round(CamX);

    public void Follow(World w, int? x, double ease = 0.12)
    {
        var target = (x ?? w.Level.Hatches[0].X) - 32;
        target = Math.Clamp(target, 0, w.W - 64);
        CamX += (target - CamX) * ease;
    }

    public void Snap(World w, int x) => CamX = Math.Clamp(x - 32, 0, w.W - 64);

    /// <summary>Draws rows 0..rows-1 of the level at screen rows oy.., scrolled to camX.</summary>
    public void DrawWorld(IDisplay d, World w, int camX, int oy, int rows, int tick, IReadOnlyList<Picker>? pickers = null, int frame = 0)
    {
        var dark = w.Level.Dark;
        if (dark) Light(w, camX, rows);
        for (var y = 0; y < rows; y++)
        for (var x = 0; x < 64; x++)
        {
            var wx = x + camX;
            var c = wx < w.W ? Look.Terrain(w, wx, y, tick) : Look.Black;
            if (dark && w.At(wx, y) != Cell.Lava) c = Look.Scale(c, light[y * 64 + x]);
            d.SetPixel(x, oy + y, c);
        }

        void P(int x, int y, Color c)
        {
            if (y >= 0 && y < rows && x >= 0 && x < 64) d.SetPixel(x, oy + y, c);
        }

        // Hatches: a grey box whose trapdoor opens while walkers are still coming.
        foreach (var (hx, hy, _) in w.Level.Hatches)
        {
            var open = !w.AllReleased && w.Tick >= World.FirstRelease - 10;
            for (var i = -3; i <= 3; i++)
            {
                P(hx + i - camX, hy - 1, Color.FromArgb(135, 150, 168));
                P(hx + i - camX, hy, Color.FromArgb(91, 103, 121));
            }
            for (var j = -3; j <= -2; j++)
            for (var i = -2; i <= 2; i++)
                P(hx + i - camX, hy + j, Color.FromArgb(59, 69, 84));
            if (!open)
                for (var i = -2; i <= 2; i++)
                    P(hx + i - camX, hy + 1, Color.FromArgb(107, 120, 137));
        }

        // The door: a brass frame with a green glow and a lamp blinking over it.
        if (w.Level.Count > 0)
        {
            var (ex, ey) = w.Level.Exit;
            for (var j = 0; j < 6; j++)
            {
                P(ex - 2 - camX, ey - j, Look.Gold);
                P(ex + 2 - camX, ey - j, Look.Gold);
            }
            for (var i = -2; i <= 2; i++) P(ex + i - camX, ey - 6, Look.Gold);
            for (var j = 0; j < 5; j++)
            for (var i = -1; i <= 1; i++)
                P(ex + i - camX, ey - j, Look.Scale(Color.FromArgb(47, 224, 122), 0.4 + 0.3 * Math.Sin(tick * 0.2 + j + i)));
            P(ex - camX, ey - 8, tick % 20 < 10 ? Look.White : Color.FromArgb(125, 255, 160));
        }

        foreach (var wk in w.Walkers)
        {
            if (!wk.Active) continue;
            DrawWalker(wk, wk.X - camX, wk.Y, tick, frame, pickers, P);
        }

        foreach (var f in w.Fx)
        {
            var a = Math.Min(1.0, f.Life / 10.0);
            if (f.Ring)
            {
                var r = 11 - f.Life;
                for (var k = 0; k < 24; k++)
                    P((int)Math.Round(f.X - camX + Math.Cos(k * 0.2618) * r), (int)Math.Round(f.Y + Math.Sin(k * 0.2618) * r), Look.Scale(f.C, a));
            }
            else P((int)Math.Round(f.X - camX), (int)Math.Round(f.Y), Look.Scale(f.C, a));
        }

        // Selected walkers scrolled out of view get an arrow at the edge.
        if (pickers == null) return;
        for (var i = 0; i < pickers.Count; i++)
        {
            var p = pickers[i];
            foreach (var wk in w.Walkers)
            {
                if (!wk.Active || wk.Id != p.Cursor && !p.Group.Contains(wk.Id)) continue;
                var x = wk.X - camX;
                if (x is >= 0 and < 64) continue;
                var c = wk.Id == p.Cursor ? Look.CursorColour[i] : Look.GroupColour[i];
                var ax = x < 0 ? 0 : 63;
                var bx = x < 0 ? 1 : 62;
                P(ax, wk.Y - 1, c);
                P(bx, wk.Y - 2, c);
                P(bx, wk.Y, c);
            }
        }
    }

    private static void DrawWalker(Walker w, int x, int y, int tick, int frame, IReadOnlyList<Picker>? pickers, Action<int, int, Color> P)
    {
        var cursorOf = -1;
        var groupOf = -1;
        if (pickers != null)
            for (var i = 0; i < pickers.Count; i++)
            {
                if (pickers[i].Cursor == w.Id && cursorOf < 0) cursorOf = i;
                if (pickers[i].Group.Contains(w.Id) && groupOf < 0) groupOf = i;
            }

        var refused = w.Refused > 0 && w.Refused % 4 < 2;
        var blink = refused || cursorOf >= 0 && frame % 16 < 6;
        var flash = refused ? Look.Refused : cursorOf >= 0 ? Look.CursorColour[cursorOf] : Look.White;
        var hat = w.Fuse > 0 ? (tick % 8 < 4 ? Look.White : Look.Body)
            : w.Brolly && w.Climber ? (tick % 30 < 15 ? Look.Canopy : Look.Green)
            : w.Brolly ? Look.Canopy : w.Climber ? Look.Green : Look.Hat;

        P(x, y, blink ? flash : Look.Legs);
        P(x, y - 1, blink ? flash : Look.Body);
        P(x, y - 2, blink ? flash : hat);
        if (w.Act == Act.Walk && w.Step % 2 == 1) P(x - w.Dir, y, Look.Legs);
        if (w.Act == Act.Block)
        {
            P(x - 1, y - 1, Look.Body);
            P(x + 1, y - 1, Look.Body);
        }
        else if ((tick >> 2) % 4 != 0) P(x - w.Dir, y - 1, Look.Key);

        var top = y - 4;
        if (w.Floating)
        {
            for (var i = -1; i <= 1; i++) P(x + i, y - 4, Look.Canopy);
            P(x, y - 3, Look.Handle);
            top = y - 6;
        }
        if (w.Spark > 0)
        {
            if (w.Act == Act.Ram) P(x + w.Dir, y - 1, Color.FromArgb(255, 207, 112));
            else P(x + (tick % 2 == 0 ? -1 : 1), y, Look.Of(Job.Dig).Colour);
        }
        if (w.Act == Act.Stair && w.Bricks <= 3 && tick % 10 < 5) P(x + w.Dir, y, Look.White);
        if (w.Fuse > 0)
        {
            var digit = ((w.Fuse + 29) / 30).ToString();
            var fx = x - 1;
            for (var j = 0; j < 5; j++)
            for (var i = 0; i < 3; i++)
                if (TinyDigit(digit[0], i, j)) P(fx + i, top - 5 + j, Look.Of(Job.Pop).Colour);
            top -= 6;
        }

        if (cursorOf >= 0 || groupOf >= 0)
        {
            var who = cursorOf >= 0 ? cursorOf : groupOf;
            var c = cursorOf >= 0 ? Look.CursorColour[who] : frame % 20 < 12 ? Look.GroupColour[who] : Look.GroupDim[who];
            P(x, top, c);
            P(x - 1, top - 1, c);
            P(x + 1, top - 1, c);
        }
    }

    private static readonly string[] Digits = { "75557", "26227", "71747", "71317", "55711", "74717", "74757", "71122", "75757", "75717" };

    private static bool TinyDigit(char d, int i, int j) => d is >= '0' and <= '9' && ((Digits[d - '0'][j] - '0') & (4 >> i)) != 0;

    private void Light(World w, int camX, int rows)
    {
        Array.Fill(light, 0.05f);
        void Lamp(int cx, int cy, int r)
        {
            for (var y = Math.Max(0, cy - r); y <= Math.Min(rows - 1, cy + r); y++)
            for (var x = Math.Max(0, cx - r); x <= Math.Min(63, cx + r); x++)
            {
                var d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                var v = (float)(1 - d / (r + 1));
                if (v > light[y * 64 + x]) light[y * 64 + x] = v;
            }
        }

        foreach (var wk in w.Walkers)
            if (wk.Active && wk.X - camX is > -9 and < 73)
                Lamp(wk.X - camX, wk.Y - 1, 8);
        foreach (var (hx, hy, _) in w.Level.Hatches) Lamp(hx - camX, hy, 6);
        Lamp(w.Level.Exit.X - camX, w.Level.Exit.Y - 3, 10);
        for (var y = 0; y < rows; y++)
        for (var x = 0; x < 64; x++)
            if (w.At(x + camX, y) == Cell.Lava && (y == 0 || w.At(x + camX, y - 1) != Cell.Lava))
                Lamp(x, y, 4);
    }

    // ---------- HUD and board ----------

    /// <summary>The bottom five rows for one player: job, how many left, the job strip, home/need.</summary>
    public static void DrawHud(IDisplay d, World w, Picker p, bool fast, int secondsLeft, int frame)
    {
        for (var y = 59; y < 64; y++)
        for (var x = 0; x < 64; x++)
            d.SetPixel(x, y, Look.Black);
        var info = Look.Of(p.Job);
        Look.Glyph(d, info.Glyph, 0, 59, info.Colour);
        var left = w.Charges[(int)p.Job];
        var n = left.ToString();
        TinyFont.Draw(d, 13 - TinyFont.Width(n), 59, left > 0 ? Look.White : Look.Refused, n);

        if (p.ToastTicks > 0) TinyFont.Draw(d, 16, 59, Look.Of(Job.Pop).Colour, p.Toast);
        else
        {
            for (var i = 0; i < p.Jobs.Length; i++)
            {
                var j = Look.Of(p.Jobs[i]);
                var c = i == p.JobIndex ? j.Colour : Look.Scale(j.Colour, w.Charges[(int)p.Jobs[i]] > 0 ? 0.4 : 0.12);
                for (var k = 0; k < 3; k++)
                {
                    d.SetPixel(16 + i * 3, 60 + k, c);
                    d.SetPixel(17 + i * 3, 60 + k, c);
                }
                if (i == p.JobIndex)
                {
                    d.SetPixel(16 + i * 3, 63, Look.White);
                    d.SetPixel(17 + i * 3, 63, Look.White);
                }
            }
            if (secondsLeft <= 30 && secondsLeft >= 0)
            {
                if (frame % 20 < 14) TinyFont.Draw(d, 38, 59, Look.Refused, secondsLeft.ToString());
            }
            else if (fast && frame % 20 < 14) TinyFont.Draw(d, 38, 59, Look.Of(Job.Pop).Colour, ">>");
        }

        var home = $"{w.Home}/{w.Level.Need}";
        TinyFont.Draw(d, 64 - TinyFont.Width(home), 59, w.Won ? Look.Green : Look.White, home);
    }

    /// <summary>The job board, full screen: tiles with counts, the demo stage, the name and line, hints.</summary>
    public void DrawBoard(IDisplay d, Board b, World w, int frame)
    {
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
            d.SetPixel(x, y, Look.Black);

        var n = b.Tiles.Length;
        var left = (64 - (n * 8 - 1)) / 2;
        for (var i = 0; i < n; i++)
        {
            var x0 = left + i * 8;
            var job = b.Tiles[i];
            var glyph = job is { } j ? Look.Of(j).Glyph : Look.EndGlyph;
            var colour = job is { } j2 ? Look.Of(j2).Colour : Look.EndColour;
            var count = job is { } j3 ? w.Charges[(int)j3] : -1;
            var sel = i == b.Index;
            var shade = sel ? 1.0 : count == 0 ? 0.18 : 0.5;
            if (sel)
            {
                var frameColour = frame % 30 < 20 ? colour : Look.Scale(colour, 0.5);
                for (var k = 0; k < 7; k++)
                {
                    d.SetPixel(x0 + k, 1, frameColour);
                    d.SetPixel(x0 + k, 9, frameColour);
                }
                for (var k = 1; k < 9; k++)
                {
                    d.SetPixel(x0, k, frameColour);
                    d.SetPixel(x0 + 6, k, frameColour);
                }
            }
            Look.Glyph(d, glyph, x0 + 1, 3, Look.Scale(colour, shade));
            if (count >= 0)
            {
                var t = count.ToString();
                TinyFont.Draw(d, x0 + (7 - TinyFont.Width(t)) / 2, 11, count == 0 ? Look.Scale(Look.Refused, sel ? 1 : 0.6) : Look.Scale(Look.White, sel ? 1 : 0.55), t);
            }
        }

        var rule = Color.FromArgb(30, 30, 44);
        for (var x = 0; x < 64; x++)
        {
            d.SetPixel(x, 16, rule);
            d.SetPixel(x, 17 + Board.StageRows, rule);
        }

        if (b.Current is { } cur && b.Demo != null)
        {
            DrawWorld(d, b.Demo, 0, 17, Board.StageRows, b.Demo.Tick, null, frame);
            var info = Look.Of(cur);
            var left2 = w.Charges[(int)cur];
            var line = $"{info.Name} {left2} LEFT";
            var x = (64 - TinyFont.Width(line)) / 2;
            TinyFont.Draw(d, x, 47, info.Colour, info.Name);
            TinyFont.Draw(d, x + TinyFont.Width(info.Name + " ") + 1, 47, left2 > 0 ? Look.White : Look.Refused, $"{left2} LEFT");
            Look.Centre(d, info.Line, 53, Look.Dim);
        }
        else
        {
            Look.Centre(d, "FINISH THE", 23, Look.White);
            Look.Centre(d, "LEVEL NOW", 30, Look.White);
            Look.Centre(d, $"HOME {w.Home}/{w.Level.Need}", 37, w.Won ? Look.Green : Look.Of(Job.Pop).Colour);
            Look.Centre(d, "END", 47, Look.EndColour);
            Look.Centre(d, b.Confirm ? "G AGAIN TO END" : w.Won ? "LEVEL CLEARED" : "COSTS A TRY", 53, b.Confirm && frame % 16 < 10 ? Look.Refused : Look.Dim);
        }

        TinyFont.Draw(d, 1, 59, Color.FromArgb(61, 220, 106), "G PICK");
        var back = "B BACK";
        TinyFont.Draw(d, 64 - TinyFont.Width(back) - 1, 59, Color.FromArgb(61, 139, 255), back);
    }
}
