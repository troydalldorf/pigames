namespace LastOrders.Bits;

/// <summary>Paints a <see cref="World"/> into a <see cref="Canvas"/>: the room, Pim, the cast, effects, overlays and the text bar.</summary>
public static class Art
{
    private const int RH = World.RH;
    private static readonly string[] VerbColour = { "#5fe0ff", "#ffd23f", "#5ff08a", "#ff7ad0" };
    private static readonly Dictionary<string, string> Who = new() { ["glorb"] = "#5ff08a", ["trucker"] = "#8fb4ff", ["bell"] = "#ffd23f", ["pim"] = "#fbefe0" };

    private static readonly string[][] VerbIcon =
    {
        new[] { ".......", "..ccc..", ".c...c.", "c..k..c", ".c...c.", "..ccc..", "......." },
        new[] { "c.c.c..", "c.c.c..", "ccccc.c", "cccccc.", "ccccc..", ".ccc...", ".ccc..." },
        new[] { "..c.c..", ".ccccc.", "cc...cc", ".c.k.c.", "cc...cc", ".ccccc.", "..c.c.." },
        new[] { ".ccccc.", "c.....c", "c.k.k.c", "c.....c", ".cccc..", "..c....", "c......" },
    };

    private static Dictionary<char, string> Pal(params (char K, string C)[] e) => e.ToDictionary(x => x.K, x => x.C);

    private static readonly Dictionary<string, (string[] Rows, Dictionary<char, string> Pal)> Icon = new()
    {
        ["spat"] = (new[] { "....ss", "....ss", "...b..", "..b...", ".b....", "b....." }, Pal(('s', "#cfd6e0"), ('b', "#9a6234"))),
        ["sauce"] = (new[] { "..yy..", "..rr..", ".rrrr.", ".rwwr.", ".rrrr.", ".rrrr." }, Pal(('y', "#ffd23f"), ('r', "#e8283c"), ('w', "#ffffff"))),
        ["patty"] = (new[] { "......", ".cccc.", "cccccc", "cwcccc", ".cccc.", "......" }, Pal(('c', "#9fc8ff"), ('w', "#ffffff"))),
        ["cooked"] = (new[] { "......", ".bbbb.", "bbbbbb", "bdbbdb", ".bbbb.", "......" }, Pal(('b', "#8a4a22"), ('d', "#5a2a10"))),
        ["burger"] = (new[] { ".oooo.", "oooooo", "rrrrrr", "bbbbbb", "oooooo", ".oooo." }, Pal(('o', "#e8a040"), ('r', "#ff3020"), ('b', "#6a2a10"))),
        ["card"] = (new[] { "......", "yyyyyy", "ykkkyy", "yyyyyy", "yykkky", "......" }, Pal(('y', "#ffd23f"), ('k', "#6a5000"))),
        ["suit"] = (new[] { ".gggg.", "gccccg", ".gggg.", "wwwwww", "w.ww.w", "w.ww.w" }, Pal(('g', "#cfd6e0"), ('c', "#5fe0ff"), ('w', "#eef2f6"))),
    };

    private static readonly string[] Chef = { ".www.", "wwwww", ".sss.", ".ssk.", ".sss.", "ccccc", "caaac", ".aaa." };
    private static readonly string[] Suit = { ".ggg.", "gvvvg", "gvskg", ".ggg.", "eeeee", "eeoee", "eeeee", ".eee." };
    private static readonly string[][] Legs = { new[] { ".p.p.", ".b.b." }, new[] { ".pp..", "b..b." }, new[] { ".p.p.", ".b.b." }, new[] { "..pp.", ".b..b" } };
    private static readonly string[][] SuitLegs = { new[] { ".e.e.", ".d.d." }, new[] { ".ee..", "d..d." }, new[] { ".e.e.", ".d.d." }, new[] { "..ee.", ".d..d" } };
    private static readonly Dictionary<char, string> HP = Pal(('w', "#ffffff"), ('s', "#f2b48a"), ('k', "#2a1a10"), ('c', "#e8283c"), ('a', "#f4ecdc"),
        ('p', "#3a4a9a"), ('b', "#2a2230"), ('g', "#cfd6e0"), ('v', "#5fe0ff"), ('e', "#eef2f6"), ('o', "#ff8a20"), ('d', "#556070"));
    private static readonly string[] Knot = { "..ww.", ".wwww", "ss.ss", "s.c.s", "sc.cs", ".ccc.", "p.p.p", "pp.pp", "b...b" };
    private static readonly Dictionary<char, string> TruckerPal = Pal(('b', "#2f5ac8"), ('s', "#e0a070"), ('k', "#5a3010"), ('f', "#3a9a5a"), ('w', "#ffffff"), ('r', "#ff3020"), ('m', "#2a1408"));

    private static int F(float v) => (int)MathF.Floor(v);
    private static bool Blink(float period, float t, float len) => t % period < len;

    public static void Draw(World w, Canvas c, Random fx)
    {
        c.Clear();
        if (w.Shake > 0)
        {
            c.Ox = (int)MathF.Round((float)(fx.NextDouble() - 0.5) * 3);
            c.Oy = (int)MathF.Round((float)(fx.NextDouble() - 0.5) * 2);
        }
        c.R(0, 0, 64, 64, "#000000");
        c.PushClip(0, 0, 64, RH);
        switch (w.Room)
        {
            case 0: Kitchen(w, c); break;
            case 1: Dining(w, c); break;
            default: Airlock(w, c); break;
        }
        Cast(w, c, fx);
        Effects(w, c);
        Overlays(w, c, fx);
        c.PopClip();
        Bar(w, c);
        if (w.Flash > 0) c.R(0, 0, 64, RH, "#ffffff50");
    }

    // ---------- Rooms ----------

    private static void Checker(World w, Canvas c, string a, string b, bool disco)
    {
        string[] lights = { "#b0303f", "#a8881c", "#2f9a7a", "#2f60a8" };
        var beat = F(w.T * 5) % 9;
        for (var y = 30; y < RH; y++)
        for (var x = 0; x < 64; x++)
        {
            var col = (((x >> 2) + (y >> 2)) & 1) == 1 ? a : b;
            if (disco && ((x >> 2) * 7 + (y >> 2) * 3) % 9 == beat) col = lights[((x >> 2) + (y >> 2)) % 4];
            c.P(x, y, col);
        }
    }

    private static void Kitchen(World w, Canvas c)
    {
        var t = w.T;
        c.R(0, 0, 64, 30, "#121a28");
        for (var y = 5; y < 30; y += 6) c.R(0, y, 64, 1, "#111a28");
        for (var x = 3; x < 64; x += 6)
        for (var y = 0; y < 30; y += 12) c.R(x, y, 1, 6, "#111a28");
        Checker(w, c, "#2a2e42", "#181a2a", false);
        // Lamp over the grill, swinging.
        var lx = 23 + (int)MathF.Round(MathF.Sin(t * 1.4f) * 1.2f);
        c.R(23, 0, 1, 3, "#555555");
        c.R(lx - 2, 3, 5, 2, "#aab4c4");
        c.P(lx, 5, "#ffe9a0");
        // Fryer.
        c.R(3, 21, 11, 11, "#535b68");
        c.R(3, 21, 11, 1, "#a0a8b6");
        c.R(4, 22, 9, 2, "#e8a33a");
        for (var i = 0; i < 3; i++)
        {
            var bx = 5 + (i * 3 + F(t * 2)) % 8;
            if ((t * 3 + i) % 1 < 0.5f) c.P(bx, 22, "#ffe0a0");
        }
        c.R(5, 25, 7, 1, "#5a6272");
        c.R(5, 28, 7, 1, "#5a6272");
        // Grill.
        c.R(16, 23, 14, 9, "#3c4250");
        c.R(16, 22, 14, 2, "#2b2b2b");
        for (var x = 17; x < 29; x += 3) c.P(x, 23, (t * 4 + x) % 2 < 1 ? "#ff5a1f" : "#d8401a");
        c.R(18, 27, 2, 2, "#ff5a1f");
        c.R(26, 27, 2, 2, "#ff5a1f");
        if (w.Grill > 0)
        {
            var k = (w.T - w.GrillAt) / 4;
            var col = w.Grill == 1 ? Canvas.Mix("#9fc8ff", "#8a4a22", k) : w.Grill == 2 ? "#8a4a22" : "#ff3020";
            c.R(20, 20, 6, 2, col);
            if (w.Grill == 1 && k > 0.2f) c.P(20 + F(t * 8) % 6, 20, "#5a2a10");
            if (w.Grill == 3 && t % 0.4f < 0.2f) c.R(21, 19, 4, 1, "#ffb020");
        }
        // Spatula on its hook.
        if (!w.Got.Contains("spat"))
        {
            var sw = (int)MathF.Round(MathF.Sin(t * 2) * 0.6f);
            c.P(31, 9, "#888888");
            c.R(31, 10, 1, 5, "#9a6234");
            c.R(30 + sw, 15, 3, 3, "#cfd6e0");
        }
        // Shelf and Nova sauce.
        c.R(35, 13, 10, 1, "#8a5a30");
        if (!w.Got.Contains("sauce"))
        {
            c.R(39, 6, 2, 1, "#ffd23f");
            c.R(38, 7, 4, 6, "#e8283c");
            c.R(39, 9, 2, 2, "#ffffff");
            if (t % 2 < 0.1f) c.P(41, 8, "#ffffff");
        }
        c.R(36, 10, 2, 3, "#3fae5a");
        c.R(43, 11, 1, 2, "#d8d0b8");
        // Walk-in freezer: its door swings open when you go in.
        var open = w.FreezerOpen();
        c.R(46, 4, 11, 28, "#0e2a3a");
        c.R(47, 6, 9, 1, "#3a6a80");
        c.R(47, 14, 9, 1, "#3a6a80");
        c.R(47, 22, 9, 1, "#3a6a80");
        var dw = Math.Max(1, (int)MathF.Round(11 * (1 - open * 0.8f)));
        c.R(46, 4, dw, 28, "#526870");
        c.R(46, 4, dw, 1, "#8aa4ae");
        if (dw > 8)
        {
            c.R(54, 12, 1, 8, "#8a96a6");
            for (var i = 0; i < 5; i++) c.P(47 + i * 2, 6 + i * 3 % 7, "#ffffff");
        }
        // Swing door to the dining room.
        c.R(59, 8, 5, 24, "#5e3e1e");
        c.R(60, 12, 3, 3, "#ffd27a");
        // The nervous cleaning bot.
        var b = w.BotX;
        if (b > -5 && b < 68)
        {
            c.R(b, 45, 4, 2, "#9aa4b4");
            c.P(b + (w.BotD > 0 ? 3 : 0), 44, t % 0.4f < 0.2f ? "#ff3020" : "#601010");
            c.P(b + 1, 47, "#333333");
            c.P(b + 2, 47, "#333333");
        }
    }

    private static void Dining(World w, Canvas c)
    {
        var t = w.T;
        c.R(0, 0, 64, 30, "#2e0e1a");
        c.R(0, 23, 64, 2, "#7a8088");
        c.R(0, 25, 64, 1, "#8a96a6");
        Checker(w, c, "#38322c", "#16121a", w.Juke);
        // Window: stars, and Zoob drifting past.
        c.R(17, 3, 15, 15, "#7a8088");
        c.R(18, 4, 13, 13, "#05030a");
        for (var i = 0; i < 9; i++) c.P(18 + (i * 7 + t * 2) % 13, 4 + i * 5 % 13, (i + F(t * 3)) % 3 != 0 ? "#8890b0" : "#ffffff");
        c.PushClip(18, 4, 13, 13);
        var zx = 18 + t * 1.2f % 24 - 4;
        for (var dy = -5; dy <= 5; dy++)
        {
            var hw = (int)MathF.Floor(MathF.Sqrt(30 - dy * dy));
            c.R(zx - hw + 6, 11 + dy, hw * 2, 1, dy % 3 == 0 ? "#a85fd0" : dy % 2 != 0 ? "#ff9a4a" : "#e8703a");
        }
        if (w.Star is { } star)
        {
            var k = w.T - star;
            if (k < 0.5f)
            {
                float sx = 30 - k * 30, sy = 5 + k * 12;
                c.P(sx, sy, "#ffffff");
                c.P(sx + 1, sy - 1, "#aaaabb");
                c.P(sx + 2, sy - 1, "#555566");
            }
        }
        c.PopClip();
        // EAT neon, the A on the blink.
        var flicker = MathF.Sin(t * 23) > 0.6f && t % 5 < 1.2f;
        c.Text(45, 3, "#ff4d63", "E");
        c.Text(50, 3, flicker ? "#40101a" : "#ff4d63", "A");
        c.Text(55, 3, "#ff4d63", "T");
        c.R(44, 1, 15, 1, "#ff4d6380");
        c.R(44, 9, 15, 1, "#ff4d6380");
        // Booth, sleeping trucker, table.
        c.R(1, 19, 18, 13, "#741e28");
        c.R(1, 19, 18, 1, "#ff5a6a");
        Trucker(w, c);
        c.R(3, 24, 14, 2, "#a09888");
        c.R(9, 26, 2, 6, "#8a96a6");
        // Jukebox.
        string[] bulbs = { "#ff4d63", "#ffd23f", "#5ff0c0", "#5fa0ff", "#ff7ad0" };
        c.R(33, 13, 8, 19, "#844420");
        c.R(34, 12, 6, 1, "#844420");
        c.R(35, 11, 4, 1, "#844420");
        for (var i = 0; i < 5; i++) c.R(34 + i % 2 * 5, 15 + i * 3, 1, 2, bulbs[(i + F(t * (w.Juke ? 8 : 2))) % 5]);
        c.R(35, 16, 4, 6, w.Juke ? (t % 0.5f < 0.25f ? "#ffe9a0" : "#ffc860") : "#5a3018");
        c.R(35, 24, 4, 1, "#222222");
        // Airlock door, with its lamp red until the way is clear.
        c.R(53, 11, 11, 21, "#4a5260");
        for (var x = 53; x < 64; x += 4) c.R(x, 11, 2, 2, "#ffd23f");
        c.R(56, 15, 5, 5, "#2a3040");
        c.R(57, 16, 3, 3, w.GlorbGone ? "#5ff08a" : "#ff4d63");
        if (w.Puddle)
        {
            for (var i = 0; i < 11; i++) c.P(45 + i, 33 + (i % 3 == 0 ? 1 : 0), "#2fae55");
            c.P(47, 32, "#9fffc0");
        }
        if (!w.GlorbGone && w.Dead?.Kind != "absorb") GlorbNow(w, c);
    }

    private static void Airlock(World w, Canvas c)
    {
        var t = w.T;
        c.R(0, 0, 64, 30, "#191d26");
        for (var x = 2; x < 64; x += 8)
        for (var y = 3; y < 30; y += 8) c.P(x, y, "#5a6272");
        for (var y = 30; y < RH; y++) c.R(0, y, 64, 1, y % 2 == 1 ? "#161a22" : "#222630");
        for (var x = 0; x < 64; x += 5) c.R(x, 30, 1, RH - 30, "#20242e");
        c.R(15, 42, 9, 3, "#15181f");
        for (var x = 16; x < 23; x += 2) c.R(x, 42, 1, 3, "#4a5162");
        var alarm = (w.Won && w.Wt < 2) || w.Dead?.Kind == "pop";
        // Suit locker.
        c.R(3, 5, 11, 27, "#94521c");
        if (w.LockerOpen)
        {
            var k = Math.Min(1, (w.T - (w.LockerAt ?? 0)) / 0.4f);
            c.R(4, 6, 9, 25, "#2a1a10");
            if (!w.Got.Contains("suit"))
            {
                c.R(6, 8, 5, 5, "#cfd6e0");
                c.R(7, 9, 3, 2, "#5fe0ff");
                c.R(5, 14, 7, 10, "#eef2f6");
                c.R(7, 16, 3, 1, "#ff8a20");
            }
            c.R(13, 5, Math.Max(1, (int)MathF.Round(9 - k * 6)), 27, "#e8904a");
        }
        else
        {
            c.R(4, 10, 9, 1, "#a85a1a");
            c.R(4, 13, 9, 1, "#a85a1a");
            c.R(11, 18, 2, 3, "#222222");
            c.P(11, 18, t % 1 < 0.5f ? "#ff3020" : "#601010");
        }
        // The sign you should read, and the big red button.
        var sc = t % 1 < 0.6f ? "#ffd23f" : "#a08020";
        c.Text(18, 6, sc, "SUIT");
        c.Text(20, 12, sc, "UP!");
        var pressed = w.Pressed is { } pa && w.T - pa < 0.4f ? 1 : 0;
        c.R(21, 19, 9, 9, "#b89420");
        c.R(22, 20, 7, 7, "#222222");
        c.R(23, 21 + pressed, 5, 5 - pressed, "#e8283c");
        if (pressed == 0) c.R(24, 21, 2, 1, "#ff8080");
        // Space behind the hatch, with the Glorbs' ship docked.
        c.R(39, 4, 24, 28, "#05030a");
        for (var i = 0; i < 10; i++)
        {
            var sx = 40 + (i * 7 + (w.Hatch > 0 ? t * 20 : 0)) % 22;
            c.P(sx, 6 + i * 11 % 24, i % 3 != 0 ? "#8890b0" : "#ffffff");
        }
        c.R(52, 12, 8, 4, "#3fdc6a");
        c.R(54, 10, 4, 2, "#9fffc0");
        var hy = -w.Hatch * 27;
        c.R(39, 4 + hy, 24, 28, "#454c5a");
        c.R(39, 4 + hy, 24, 1, "#6a7280");
        for (var y = 6; y < 31; y += 6) c.R(40, 4 + hy + y, 22, 1, "#323844");
        c.R(47, 10 + hy, 8, 8, "#2a3040");
        c.R(48, 11 + hy, 6, 6, "#5fe0ff");
        c.R(36, 4, 3, 28, "#323844");
        c.R(39, 0, 24, 4, "#323844");
        // Beacon sweeping along the frame; red and fast when the hatch blows.
        var bc = alarm ? "#ff3020" : "#ffb020";
        var ph = t * (alarm ? 8 : 2) % 2;
        var bx = 44 + (int)MathF.Round(MathF.Abs(ph - 1) * 12);
        c.R(43, 1, 15, 2, "#2a2e38");
        c.R(bx, 1, 2, 2, bc);
        c.P(bx - 1, 1, bc + "66");
        c.P(bx + 2, 1, bc + "66");
        if (alarm && t % 0.4f < 0.2f) c.R(0, 0, 64, RH, "#ff000030");
    }

    private static void Trucker(World w, Canvas c)
    {
        var d = w.Dead?.Kind == "pretzel" ? w.Dead.T : -1;
        var rise = d >= 0 ? Math.Min(6, d * 16) : 0;
        var growl = w.GrowlAt is { } g && w.T - g < 1.2f;
        var awake = d >= 0 || growl;
        var shake = growl ? F(w.T * 24) % 2 : 0;
        var breath = !awake && MathF.Sin(w.T * 1.6f) > 0 ? 1 : 0;
        float x0 = 7 + shake, y0 = 13 - rise - breath;
        c.Spr(new[] { "..bbbb..", ".bbbbbbb", "..ssss..", awake ? (d >= 0 ? "..rwrs.." : "..wkss..") : "..kkss..", awake ? "..smms.." : "..ssss.." }, x0, y0, TruckerPal);
        c.Spr(new[] { ".ffffff.", "ffffffff", "ffffffff", "ffffffff" }, x0, 13 - rise + 5, TruckerPal);
        if (d >= 0)
        {
            c.P(x0 - 1, y0 + 4, "#e0a070");
            c.P(x0 + 8, y0 + 4, "#e0a070");
            c.P(x0 - 1, y0 + 3, "#e0a070");
            c.P(x0 + 8, y0 + 3, "#e0a070");
        }
        if (!w.Got.Contains("card")) c.R(x0 + 5, 13 - rise + 7, 2, 1, w.T % 1.5f < 0.1f ? "#ffffff" : "#ffd23f");
    }

    private sealed class GlorbLook
    {
        public float Sc = 1, Sx = 1, Sy = 1, Red;
        public bool Mouth, Blink;
    }

    private static void GlorbNow(World w, Canvas c)
    {
        var k = w.Fed is { } f ? w.T - f : -1;
        var op = new GlorbLook { Mouth = w.Msg?.Who == "glorb" && F(w.T * 8) % 2 == 1, Blink = w.T % 3.7f < 0.13f };
        var baseY = 34f;
        if (w.SpitAt is { } s && w.T - s < 0.3f)
        {
            op.Sy = 0.8f;
            op.Sx = 1.2f;
        }
        if (k >= 0)
        {
            op.Sc = 1 + Math.Max(0, MathF.Sin(Math.Min(k, 0.5f) / 0.5f * MathF.PI)) * 0.3f;
            op.Red = Math.Clamp((k - 0.3f) / 0.9f, 0, 1);
            op.Mouth = k < 0.4f;
            if (k > 1.2f && k < 1.9f) baseY -= MathF.Round(MathF.Abs(MathF.Sin((k - 1.2f) * 14)) * 3);
        }
        Glorb(w, c, (int)MathF.Round(w.Gx), baseY, op);
    }

    private static void Glorb(World w, Canvas c, int cx, float baseY, GlorbLook op)
    {
        string[] green = { "#3fdc6a", "#1f8a3a", "#b0ffc8" }, red = { "#ff3020", "#a01810", "#ffb0a0" };
        var h = (int)MathF.Round(11 * op.Sc * op.Sy);
        for (var r = 0; r < h; r++)
        {
            var fy = r / (float)h;
            var col = (h - r) / (float)h <= op.Red ? red : green;
            var half = Math.Max(0, (int)MathF.Round((MathF.Sin(fy * 3) * 5.5f + 1) * op.Sc * op.Sx + MathF.Sin(w.T * 5 + r * 0.6f) * 0.6f));
            c.R(cx - half, baseY - h + r, half * 2 + 1, 1, r == 0 ? col[1] : col[0]);
            c.P(cx - half, baseY - h + r, col[1]);
            c.P(cx + half, baseY - h + r, col[1]);
        }
        var top = baseY - h;
        var main = op.Red > 0.6f ? red : green;
        c.P(cx - 3 * op.Sc, top + 3, main[2]);
        var ey = top + MathF.Round(4 * op.Sc);
        var dx = w.X + 2 < cx ? 0 : 1;
        if (op.Blink)
        {
            c.R(cx - 3, ey + 1, 2, 1, "#111111");
            c.R(cx + 2, ey + 1, 2, 1, "#111111");
        }
        else
        {
            c.R(cx - 3, ey, 2, 2, "#ffffff");
            c.R(cx + 2, ey, 2, 2, "#ffffff");
            c.P(cx - 3 + dx, ey + 1, "#111111");
            c.P(cx + 2 + dx, ey + 1, "#111111");
        }
        if (op.Mouth) c.R(cx - 1, ey + 3, 3, 2, "#0b3a18");
        else c.R(cx - 1, ey + 3, 3, 1, main[1]);
    }

    // ---------- Pim ----------

    private sealed class Pose
    {
        public bool Flip, Blink, Glance, Mouth, NoHat, Up, Brow;
        public int Frame, Bob, Arm;
        public string? Tint;
    }

    private static void Hero(World w, Canvas c, float x, float y, Pose op)
    {
        var suited = w.Suited;
        var body = (string[])(suited ? Suit : Chef).Clone();
        var legs = (suited ? SuitLegs : Legs)[op.Frame];
        if (op.Blink) body[suited ? 2 : 3] = suited ? "gvssg" : ".sss.";
        else if (op.Glance) body[suited ? 2 : 3] = suited ? "gvksg" : ".sks.";
        if (op.Mouth && !suited) body[4] = ".skk.";
        if (op.NoHat && !suited)
        {
            body[0] = ".....";
            body[1] = ".....";
        }
        var yy = (int)MathF.Floor(y + 0.5f) - 9 - op.Bob;
        var xx = (int)MathF.Floor(x + 0.5f);
        c.Spr(body, xx, yy, HP, op.Flip, op.Tint);
        c.Spr(legs, xx, yy + 8, HP, op.Flip, op.Tint);
        string Col(char k) => op.Tint ?? HP[k];
        if (op.Arm > 0)
        {
            var dir = op.Flip ? -1 : 1;
            var sx = op.Flip ? xx - 1 : xx + 5;
            for (var i = 0; i < op.Arm; i++) c.P(sx + dir * i, yy + 5 - (op.Up ? i : 0), i == op.Arm - 1 ? Col('s') : Col(suited ? 'e' : 'c'));
        }
        if (op.Brow)
        {
            var sx = op.Flip ? xx - 1 : xx + 5;
            c.P(sx, yy + 3, Col('s'));
            c.P(sx, yy + 2, Col('s'));
        }
    }

    private static Pose Everyday(World w)
    {
        var a = w.Anim;
        var op = new Pose { Flip = w.Face < 0, Frame = w.WalkF, Bob = w.WalkF % 2, Blink = w.T % 3.3f < 0.12f };
        if (a != null)
        {
            var k = Math.Min(1, a.T / a.Dur * 2);
            if (a.Kind is "reach" or "push")
            {
                op.Arm = 1 + (int)MathF.Round(k * 2);
                op.Up = a.High;
            }
            if (a.Kind == "look") op.Brow = true;
            if (a.Kind == "talk") op.Mouth = F(a.T * 12) % 2 == 1;
        }
        else if (w.Msg is { Who: "pim" } m && !m.Typed) op.Mouth = F(w.T * 10) % 2 == 1;
        else if (w.Idle > 4)
        {
            op.Glance = w.Idle % 6 < 2.5f;
            if (w.Idle % 9 > 7.6f) op.Mouth = true;
        }
        if (w.Room == 1 && w.Juke && w.Idle > 0.4f && a == null)
        {
            op.Bob = F(w.T * 5) % 2;
            op.Flip = F(w.T * 2.5f) % 2 == 0;
        }
        if (w.SuitAt is { } st && w.T - st < 0.8f) op.Flip = F(w.T * 12) % 2 == 1;
        return op;
    }

    private static void Cast(World w, Canvas c, Random fx)
    {
        var d = w.Dead;
        if (d == null)
        {
            if (!w.Won || w.X < 64)
                Hero(w, c, w.X, w.Y, w.Won && w.Hatch >= 1 && w.X >= 40 ? new Pose { Flip = F(w.Wt * 2) % 2 == 1 } : Everyday(w));
            return;
        }
        switch (d.Kind)
        {
            case "fry":
            {
                var k = Math.Min(1, d.T / 0.5f);
                var x = d.X + (5 - d.X) * k;
                var y = d.Y + (21 - d.Y) * k - MathF.Sin(k * MathF.PI) * 10;
                if (d.T < 0.5f) Hero(w, c, x, y, new Pose { Flip = true });
                else
                {
                    c.PushClip(0, 0, 64, 22);
                    Hero(w, c, 5, 21 + (d.T - 0.5f) * 12, new Pose { Flip = true });
                    c.PopClip();
                }
                if (d.T > 1.2f)
                {
                    var hy = 21 - Math.Min(3, (d.T - 1.2f) * 6) + MathF.Round(MathF.Sin(d.T * 4));
                    c.R(6, hy, 3, 1, "#ffffff");
                    c.R(5, hy + 1, 5, 1, "#ffffff");
                }
                break;
            }
            case "pretzel":
            {
                var k = Math.Min(1, d.T / 0.4f);
                var x = d.X + (16 - d.X) * k;
                var y = d.Y - k * 14;
                if (d.T < 0.4f) Hero(w, c, x, y, new Pose { Flip = true, Mouth = true });
                else
                {
                    c.Spr(Knot, x, y - 9, HP, F(d.T * 6) % 2 == 1);
                    for (var i = 0; i < 3; i++)
                    {
                        var an = d.T * 6 + i * 2.1f;
                        c.P(x + 2 + MathF.Cos(an) * 4, y - 11 + MathF.Sin(an) * 1.5f, "#ffd23f");
                    }
                }
                break;
            }
            case "absorb":
            {
                var k = Math.Min(1, d.T / 0.6f);
                Hero(w, c, w.X, w.Y, new Pose { Tint = "#6a9a70", Flip = F(d.T * 5) % 2 == 1, NoHat = d.T > 1.4f });
                c.Alpha = 0.85f;
                Glorb(w, c, (int)MathF.Round(w.Gx + (w.X + 2 - w.Gx) * k), w.Y + 2, new GlorbLook { Sc = 1 + k * 0.5f, Mouth = d.T > 1.3f && d.T < 1.6f });
                c.Alpha = 1;
                break;
            }
            case "pop":
            {
                var k = Math.Max(0, d.T - 0.25f);
                var x = d.X + k * k * 60;
                var y = d.Y - k * 10;
                Hero(w, c, x, y, new Pose { Tint = k > 0.4f ? "#9fe8ff" : null, Flip = F(d.T * 8) % 2 == 1 });
                if (k > 0.4f && fx.NextDouble() < 0.5) c.P(x + (float)fx.NextDouble() * 5, y - (float)fx.NextDouble() * 10, "#ffffff");
                break;
            }
        }
    }

    // ---------- Effects and overlays ----------

    private static void Effects(World w, Canvas c)
    {
        foreach (var p in w.Parts)
        {
            switch (p.Kind)
            {
                case 1:
                    c.P(p.X, p.Y, p.C); c.P(p.X + 1, p.Y, p.C); c.P(p.X + 2, p.Y, p.C);
                    c.P(p.X + 1, p.Y + 1, p.C);
                    c.P(p.X, p.Y + 2, p.C); c.P(p.X + 1, p.Y + 2, p.C); c.P(p.X + 2, p.Y + 2, p.C);
                    break;
                case 2:
                    c.P(p.X, p.Y, p.C); c.P(p.X + 1, p.Y, p.C); c.P(p.X + 1, p.Y - 1, p.C); c.P(p.X + 1, p.Y - 2, p.C);
                    break;
                case 3:
                    c.P(p.X, p.Y, p.C); c.P(p.X + 1, p.Y, p.C);
                    break;
                default:
                    c.P(p.X, p.Y, p.C);
                    break;
            }
        }
        foreach (var f in w.Fly)
        {
            var k = f.T / 0.45f;
            float x1 = w.X + 2, y1 = w.Y - 6;
            if (f.Back == 2)
            {
                x1 = f.X0 + 14;
                y1 = w.Y;
            }
            var x = f.X0 + (x1 - f.X0) * k;
            var y = f.Y0 + (y1 - f.Y0) * k - MathF.Sin(k * MathF.PI) * (f.Back == 2 ? 10 : 6);
            if (f.K == "hat")
            {
                c.R(x - 1, y, 3, 1, "#ffffff");
                c.R(x - 2, y + 1, 5, 1, "#ffffff");
            }
            else if (Icon.TryGetValue(f.K, out var ic)) c.Spr(ic.Rows, x - 3, y - 3, ic.Pal);
        }
        if (w.Dead == null && !w.Won && !w.InvOpen && !w.Held.Blue && w.Anim == null && w.Iris == null && w.Near() is { } h)
        {
            var col = w.T % 0.6f < 0.3f ? "#ffffff" : w.Item != null ? "#ff8a20" : VerbColour[w.Verb];
            int a = h.X0 - 1, b = h.X1 + 1, u = h.Y0 - 1, v = h.Y1 + 1;
            foreach (var (X, Y, sx, sy) in new[] { (a, u, 1, 1), (b, u, -1, 1), (a, v, 1, -1), (b, v, -1, -1) })
            {
                c.P(X, Y, col);
                c.P(X + sx, Y, col);
                c.P(X, Y + sy, col);
            }
        }
        foreach (var f in w.Floats) c.Text(MathF.Round(f.X - Canvas.TextWidth(f.S) / 2f), MathF.Round(f.Y), f.C, f.S);
    }

    private static void Overlays(World w, Canvas c, Random fx)
    {
        if (w.Iris is { } ir)
        {
            var r = ir.T < 0.22f ? (1 - ir.T / 0.22f) * 48 : (ir.T - 0.22f) / 0.28f * 48;
            float cx = w.X + 2, cy = w.Y - 5;
            for (var y = 0; y < RH; y++)
            for (var x = 0; x < 64; x++)
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) > r * r) c.P(x, y, "#000000");
        }
        if (w.Banner > 0 && w.Iris == null)
        {
            var n = World.RoomNames[w.Room];
            c.R(0, 0, 64, 7, "#000000c8");
            c.Text(32 - (Canvas.TextWidth(n) >> 1), 1, "#ffffff", n);
        }
        if (w.Held.Blue && w.Dead == null && !w.Won && w.Anim == null)
        {
            c.R(0, 0, 64, RH, "#000000b8");
            (int X, int Y)[] pos = { (32, 4), (49, 23), (32, 40), (14, 23) };
            for (var i = 0; i < 4; i++)
            {
                var (x, y) = pos[i];
                var v = World.Verbs[i];
                var width = Canvas.TextWidth(v);
                var on = i == w.Verb;
                if (on) c.R(x - (width >> 1) - 2, y - 2, width + 4, 9, VerbColour[i]);
                c.Text(x - (width >> 1), y, on ? "#000000" : VerbColour[i], v);
            }
            c.Spr(VerbIcon[w.Verb], 29, 21, Pal(('c', VerbColour[w.Verb]), ('k', "#ffffff")));
        }
        if (w.InvOpen)
        {
            c.R(0, 0, 64, RH, "#000000b8");
            c.R(1, 10, 62, 28, "#2a1733");
            c.R(1, 10, 62, 1, "#ff4d63");
            c.Text(4, 14, "#cdb8cf", "POCKETS");
            for (var i = 0; i < w.Inv.Count; i++)
            {
                var k = w.Inv[i];
                var x = 5 + i * 9;
                var y = 27 - (i == w.Cur ? (int)MathF.Round(MathF.Abs(MathF.Sin(w.T * 6))) : 0);
                if (i == w.Cur) c.R(x - 2, y - 2, 10, 10, "#ff4d63");
                c.R(x - 1, y - 1, 8, 8, "#1a0e20");
                c.Spr(Icon[k].Rows, x, y, Icon[k].Pal);
            }
        }
        if (w.Rew > 0)
        {
            for (var i = 0; i < 6; i++) c.R(0, fx.Next(RH), 64, 1, "#ffffff40");
            c.R(0, 0, 64, RH, "#ff4d6330");
            c.Text(2, 2, "#ffffff", "<<");
        }
    }

    // ---------- The bar ----------

    private static void Bar(World w, Canvas c)
    {
        c.Ox = c.Oy = 0;
        c.R(0, RH, 64, 64 - RH, "#120a18");
        c.R(0, RH, 64, 1, "#ff4d63");
        if (w.Msg is { } m)
        {
            var (a, b) = m.Pages[m.I];
            var col = Who.TryGetValue(m.Who, out var wc) ? wc : "#fbefe0";
            var n = (int)m.Ch;
            c.Text(1, RH + 3, col, a, n);
            c.Text(1, RH + 9, col, b, Math.Max(0, n - a.Length));
            if (!m.Last && m.Typed && w.T % 0.6f < 0.3f) c.P(63, 63, "#ff4d63");
        }
        else if (w.InvOpen)
        {
            var k = w.Inv[w.Cur];
            c.Text(1, RH + 3, "#ffd23f", World.ItemNames[k]);
            c.Text(1, RH + 9, "#cdb8cf", k == "suit" ? "GREEN: WEAR IT" : "GREEN: PICK");
        }
        else if (w.Dead == null && !w.Won)
        {
            var h = w.Near();
            if (w.Item != null)
            {
                c.Spr(Icon[w.Item].Rows, 1, RH + 4, Icon[w.Item].Pal);
                c.Text(9, RH + 3, "#ff8a20", World.ItemNames[w.Item]);
            }
            else
            {
                c.Spr(VerbIcon[w.Verb], 0, RH + 3, Pal(('c', VerbColour[w.Verb]), ('k', "#ffffff")));
                c.Text(9, RH + 3, VerbColour[w.Verb], World.Verbs[w.Verb]);
                var tips = "$" + w.Tips;
                c.Text(64 - Canvas.TextWidth(tips), RH + 3, "#ffd23f", tips);
            }
            if (h != null) c.Text(9, RH + 9, "#ffffff", "> " + h.Name);
        }
    }
}
