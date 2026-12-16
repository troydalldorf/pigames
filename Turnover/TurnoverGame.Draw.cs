using System.Drawing;
using Core.Display;
using Core.Fonts;
using Core.Sounds;
using Turnover.Bits;

namespace Turnover;

/// <summary>
/// The look: an open frame of braced steel, silver with a violet cast, spinning in front of a dim night scene
/// that stays put. Each 5x5 girder cell is a panel with an X in it, so a run of them reads [X][X][X]. Rails are
/// lit by the way they face on screen right now and a sheen slides over the metal, so a turn looks like metal turning.
/// </summary>
public sealed partial class TurnoverGame
{
    private const int N = TinState.N, Cell = 5, Side = N * Cell;
    private static readonly Color Silver = Color.FromArgb(200, 192, 235), Dull = Color.FromArgb(96, 88, 124),
        Gold = Color.FromArgb(255, 196, 70), Pink = Color.FromArgb(255, 96, 150), Mint = Color.FromArgb(90, 230, 175),
        Red = Color.FromArgb(255, 60, 60), GreenLit = Color.FromArgb(70, 230, 110), BlueLit = Color.FromArgb(80, 150, 255);

    private readonly LitCanvas lit = new() { BloomThreshold = .74f, BloomStrength = .55f };
    private readonly float[] plate = new float[Side * Side * 4];   // the tin before it's tilted: r, g, b, cover
    private readonly List<Spark> sparks = new();
    private float shake;
    private int sweetsInARow, lastSweetAt = -999;

    private sealed class Spark { public float X, Y, Dx, Dy, Life, Max; public Color C; public int Seat; }

    /// <summary>Where a seat's picture goes: player 2's half is turned to face them.</summary>
    private readonly record struct View(int Seat, bool Half)
    {
        public int Height => Half ? 32 : 64;
        public (int X, int Y) At(int x, int y) => !Half ? (x, y) : Seat == 0 ? (x, y + 32) : (63 - x, 31 - y);
        public bool Inside(int x, int y) => x is >= 0 and < 64 && y >= 0 && y < Height;
    }

    private sealed class Surface(LitCanvas lit, View view, float k = 1) : IDisplay
    {
        public int Width => 64;
        public int Height => view.Height;
        public void Clear() { }
        public void Update(int? frameIntervalMs) { }
        public void SetPixel(int x, int y, Color c)
        {
            if (!view.Inside(x, y)) return;
            var (px, py) = view.At(x, y);
            lit.Mix(px, py, c, k);
        }
        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
        public void DrawRectangle(int x, int y, int w, int h, Color color, Color? fillColor = null)
        {
            for (var j = 0; j < h; j++)
            for (var i = 0; i < w; i++)
                SetPixel(x + i, y + j, fillColor ?? color);
        }
    }

    // 5x5, lit from the upper left. w hat, s skin, e eye, p apron, d trousers.
    private static readonly string[] BakerRight = { ".www.", "wwwww", ".sse.", ".ppp.", ".d.d." };
    private static readonly string[] BakerLeft = { ".www.", "wwwww", ".ess.", ".ppp.", ".d.d." };
    private static readonly string[] BakerStride = { ".www.", "wwwww", ".sse.", ".ppp.", "d...d" };
    private static readonly string[][] Sweets =
    {
        new[] { ".kkk.", "k.K.k", "k...k", "k...k", ".kkk." },    // doughnut
        new[] { ".mmm.", "mmMmm", "ccccc", "mmmmm", ".mmm." },    // macaron
        new[] { "..r..", ".cCc.", "ccccc", ".bbb.", ".bbb." },    // cupcake
    };
    private static readonly string[] Cherry = { "...g.", "..g..", ".yYy.", ".yyy.", "..y.." };
    private static readonly string[] Candle = { "..f..", ".fF..", "..f..", ".www.", ".www." };

    private static (float R, float G, float B) Ink(char c) => c switch
    {
        'w' => (.92f, .92f, .98f), 's' => (.95f, .62f, .40f), 'e' => (.08f, .04f, .06f), 'p' => (1f, .30f, .52f), 'd' => (.30f, .34f, .80f),
        'k' => (1f, .34f, .58f), 'K' => (1f, .85f, .92f), 'm' => (.30f, .85f, .62f), 'M' => (.80f, 1f, .92f),
        'c' => (.95f, .80f, .58f), 'C' => (1f, .95f, .85f), 'b' => (.55f, .26f, .12f), 'r' => (1f, .15f, .2f),
        'g' => (.25f, .75f, .30f), 'y' => (1f, .68f, .12f), 'Y' => (1.1f, 1f, .6f), 'f' => (1f, .45f, .08f), 'F' => (1.2f, .95f, .4f),
        _ => (0, 0, 0),
    };

    public void Draw(IDisplay display)
    {
        lit.Clear();
        var kitchen = (Phase == TurnoverPhase.Pick ? pickRoom : RoomIndex) / Rooms.PerKitchen;
        Night(kitchen);
        if (Phase == TurnoverPhase.Pick) DrawPick(kitchen);
        else if (race)
        {
            for (var seat = 0; seat < 2; seat++) DrawHalf(new View(seat, true), tins[seat]);
            for (var x = 0; x < 64; x++) { lit.Set(x, 31, .10f, .09f, .15f); lit.Set(x, 32, .10f, .09f, .15f); }
        }
        else DrawSolo();
        DrawSparks();
        lit.Present(display);
    }

    /// <summary>The last frame's mean level, 0 to 1, for the brightness budget.</summary>
    public double MeanLevel => lit.MeanLevel();

    private static float Wave(double t) => (float)(.5 + .5 * Math.Sin(t));
    private static int Hash(int x, int y) => (x * 73856093 ^ y * 19349663) & 0x7fffffff;

    // ---------- The night behind the tin: dim, and it never turns ----------

    private void Night(int kitchen)
    {
        var t = step / 60.0;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            float v = y / 63f, r, g, b;
            switch (kitchen)
            {
                case 0: (r, g, b) = (.012f + .022f * v, .012f + .010f * v, .050f - .004f * v); break;
                case 1: (r, g, b) = (.010f, .022f + .020f * v, .040f + .020f * v); break;
                default:
                    var heat = v * v * (.75f + .25f * Wave(t * 3 + x * .3) * Wave(t * 2.1 - x * .17));
                    (r, g, b) = (.020f + .085f * heat, .008f + .022f * heat, .028f);
                    break;
            }
            lit.Set(x, y, r, g, b);
        }
        for (var i = 0; i < 22; i++)
        {
            var h = Hash(i + 3, i * 7 + 1);
            int x = h % 64, y = h / 64 % 64;
            switch (kitchen)
            {
                case 0:   // stars
                    var k = .10f + .16f * Wave(t * 1.4 + i * 2.1);
                    lit.Add(x, y, k * .8f, k * .8f, k);
                    break;
                case 1:   // icing sugar drifting down
                    lit.Add((x + (int)(Math.Sin(t + i) * 2) + 64) % 64, (int)(y + t * (3 + i % 4)) % 64, .13f, .16f, .18f);
                    break;
                default:  // embers going up
                    var up = (int)(y + 640000 - t * (5 + i % 5)) % 64;
                    lit.Add(x, up, .30f * up / 64f, .10f * up / 64f, .02f);
                    break;
            }
        }
        if (kitchen != 0) return;
        for (var y = -5; y <= 5; y++)       // a thin moon
        for (var x = -5; x <= 5; x++)
            if (x * x + y * y <= 26 && (x - 2) * (x - 2) + (y + 1) * (y + 1) > 20) lit.Set(45 + x, 17 + y, .15f, .14f, .20f);
    }

    // ---------- A tin ----------

    private void DrawTin(View view, TinPlay tin, float cx, float cy, float size, float build = 1)
    {
        var angle = tin.Angle;
        float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
        var scale = size / (MathF.Abs(cos) + MathF.Abs(sin));
        Plate(tin, angle, build);
        var h = Side / 2f;
        var reach = (int)(h * scale * 1.42f) + 2;
        var still = angle == 0 && scale == 1;
        for (var y = Math.Max(0, (int)cy - reach); y < Math.Min(view.Height, cy + reach); y++)
        for (var x = Math.Max(0, (int)cx - reach); x < Math.Min(64, cx + reach); x++)
        {
            float r = 0, g = 0, b = 0, a = 0;
            var samples = still || size == 1 ? 1 : 4;   // one sample keeps the braces sharp as they turn
            for (var q = 0; q < samples; q++)
            {
                float ox = samples == 1 ? .5f : q % 2 * .5f + .25f, oy = samples == 1 ? .5f : q / 2 * .5f + .25f;
                float dx = (x + ox - cx) / scale, dy = (y + oy - cy) / scale;
                int u = (int)MathF.Floor(dx * cos + dy * sin + h), v = (int)MathF.Floor(-dx * sin + dy * cos + h);
                if (u < 0 || v < 0 || u >= Side || v >= Side) continue;
                var i = (v * Side + u) * 4;
                var k = plate[i + 3];
                r += plate[i] * k; g += plate[i + 1] * k; b += plate[i + 2] * k; a += k;
            }
            if (a <= 0) continue;
            var (px, py) = view.At(x, y);
            lit.Mix(px, py, r / a, g / a, b / a, a / samples);
        }

        // Sweets, candles and the baker stay upright on screen whatever the tin is doing.
        (float X, float Y) Spot(float gx, float gy)
        {
            float dx = ((gx + .5f) * Cell - h) * scale, dy = ((gy + .5f) * Cell - h) * scale;
            return (cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
        }
        var small = size < .9f;
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
        {
            var c = tin.Now[x, y];
            if (c is not ('o' or '*' or 'x')) continue;
            var home = tin.Now.Home(x, y);
            if (build < 1 && Hash(home.X, home.Y) % 100 / 100f > build * 2 - 1) continue;
            var (sx, sy) = Spot(x, y);
            var beat = Wave(step * .06 + home.X + home.Y * 2);
            if (c == 'o')
            {
                var kind = (home.X * 7 + home.Y * 3) % 3;
                if (small) Blob(view, sx, sy, kind == 0 ? (1f, .34f, .58f) : kind == 1 ? (.3f, .9f, .65f) : (1f, .8f, .5f));
                else Sprite(view, Sweets[kind], sx, sy, .72f + .18f * beat);
            }
            else if (c == '*')
            {
                if (small) Blob(view, sx, sy, (1f, .7f, .1f));
                else Sprite(view, Cherry, sx, sy, .85f + .15f * beat);
                Shine(view, sx, sy, small ? 3 : 5, .30f, .18f, .03f, .5f + .5f * beat);
            }
            else
            {
                var flick = .7f + .3f * Wave(step * .31 + Hash(home.X, home.Y) % 60) * Wave(step * .23 + home.X);
                if (small) Blob(view, sx, sy, (1f * flick, .42f * flick, .06f));
                else Sprite(view, Candle, sx, sy, .9f, flick);
                Shine(view, sx, sy - (small ? 0 : 1), small ? 3 : 6, .34f, .13f, .03f, flick);
            }
        }
        if (build < 1) return;
        var p = tin.Progress;
        var walking = tin.Beat is Beat.Walk or Beat.Rise or Beat.Drift or Beat.Fall;
        float bx = walking ? tin.FromX + (tin.Now.X - tin.FromX) * p : tin.Now.X, by = walking ? tin.FromY + (tin.Now.Y - tin.FromY) * p : tin.Now.Y;
        var (hx, hy) = Spot(bx, by);
        if (tin.Beat == Beat.Dead && step / 4 % 2 == 0 && tin.Now.Dead == Death.Singed) return;
        if (small)
        {
            Dot(view, hx - .5f, hy - .8f, (.95f, .95f, 1f)); Dot(view, hx + .5f, hy - .8f, (.95f, .95f, 1f));
            Dot(view, hx - .5f, hy + .4f, (1f, .25f, .5f)); Dot(view, hx + .5f, hy + .4f, (1f, .25f, .5f));
            return;
        }
        var left = tin.Now.Face < 0;
        var pose = tin.Beat is Beat.Rise or Beat.Drift || tin.Beat == Beat.Walk && p < .5f ? BakerStride : BakerRight;
        Sprite(view, left && pose == BakerRight ? BakerLeft : pose, hx, hy, 1, mirror: left && pose == BakerStride);
    }

    // Violet in the shade, silver where the light catches it.
    private static (float R, float G, float B) Steel(float k) =>
        (k * (.74f + .16f * Math.Min(1, k)), k * (.60f + .28f * Math.Min(1, k)), k * 1.04f + .03f);

    // The tin square on: girders and cubes only. Cover 0 lets the night through.
    private void Plate(TinPlay tin, float angle, float build)
    {
        Array.Clear(plate);
        float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
        float Lit(float nx, float ny) => Math.Max(0, (nx * cos - ny * sin) * -.5f + (nx * sin + ny * cos) * -.86f);  // light from up and left
        // Each side's light, worked out once: left, right, top, bottom.
        float l = Lit(-1, 0), r = Lit(1, 0), u = Lit(0, -1), d = Lit(0, 1);
        bool Wall(int x, int y) => x is >= 0 and < N && y is >= 0 and < N && tin.Now[x, y] == '#';
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
        {
            if (!Wall(x, y)) continue;
            if (build < 1 && Math.Max(Math.Abs(x - 5.5f), Math.Abs(y - 5.5f)) < 6 - build * 8) continue;   // bolts together from the rim in
            bool wl = Wall(x - 1, y), wr = Wall(x + 1, y), wu = Wall(x, y - 1), wd = Wall(x, y + 1);
            for (var j = 0; j < Cell; j++)
            for (var i = 0; i < Cell; i++)
            {
                float k;
                if (i is 0 or 4 || j is 0 or 4)
                {
                    k = .17f;                                                    // the post between two panels
                    if (i == 0 && !wl) k = Math.Max(k, .27f + .40f * l);         // open rails catch the light
                    if (i == 4 && !wr) k = Math.Max(k, .27f + .40f * r);
                    if (j == 0 && !wu) k = Math.Max(k, .27f + .40f * u);
                    if (j == 4 && !wd) k = Math.Max(k, .27f + .40f * d);
                }
                else k = i == 2 && j == 2 ? .98f : i == j || i + j == 4 ? .74f : .02f;
                int px = x * Cell + i, py = y * Cell + j;
                if (k > .1f)
                {
                    float sx = px - Side / 2f, sy = py - Side / 2f;
                    var along = (sx * cos - sy * sin) * .6f + (sx * sin + sy * cos);
                    var sheen = Wave(along * .075 - step * .022 + angle * 3.2);
                    sheen *= sheen; sheen *= sheen; sheen *= sheen;
                    k += sheen * .34f;
                }
                var (mr, mg, mb) = Steel(k);
                Put(px, py, mr, mg, mb);
            }
        }
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
        {
            if (tin.Now[x, y] != 'B') continue;
            float ox = 0, oy = 0;
            foreach (var m in tin.Moved)
                if (m.X == x && m.Y == y && tin.Beat is Beat.Fall or Beat.Walk)
                    (ox, oy) = ((m.FromX - x) * (1 - tin.Progress), (m.FromY - y) * (1 - tin.Progress));
            int bx = (int)MathF.Round((x + ox) * Cell), by = (int)MathF.Round((y + oy) * Cell);
            for (var j = 0; j < Cell; j++)
            for (var i = 0; i < Cell; i++)
            {
                var k = .62f;
                if (i == 0) k = .50f + .40f * l; else if (i == 4) k = .50f + .40f * r;
                if (j == 0) k = .50f + .40f * u; else if (j == 4) k = .50f + .40f * d;
                if ((i * 3 + j * 5 + Hash(x, 1) % 7 + step / 9) % 23 == 0) k += .35f;   // sugar glints
                Put(bx + i, by + j, k, k * .88f, k * .66f);
            }
        }
        void Put(int px, int py, float cr, float cg, float cb)
        {
            if (px < 0 || py < 0 || px >= Side || py >= Side) return;
            var i = (py * Side + px) * 4;
            plate[i] = cr; plate[i + 1] = cg; plate[i + 2] = cb; plate[i + 3] = 1;
        }
    }

    private void Sprite(View view, string[] rows, float cx, float cy, float k, float flame = 1, bool mirror = false)
    {
        int x0 = (int)MathF.Round(cx - 2.5f), y0 = (int)MathF.Round(cy - 2.5f);
        for (var j = 0; j < 5; j++)
        for (var i = 0; i < 5; i++)
        {
            var c = rows[j][mirror ? 4 - i : i];
            if (c == '.' || !view.Inside(x0 + i, y0 + j)) continue;
            var (r, g, b) = Ink(c);
            var f = c is 'f' or 'F' ? k * flame : k;
            var (x, y) = view.At(x0 + i, y0 + j);
            lit.Set(x, y, r * f, g * f, b * f);
        }
    }

    private void Dot(View view, float cx, float cy, (float R, float G, float B) c)
    {
        int x = (int)MathF.Floor(cx), y = (int)MathF.Floor(cy);
        if (!view.Inside(x, y)) return;
        var (px, py) = view.At(x, y);
        lit.Set(px, py, c.R, c.G, c.B);
    }

    private void Blob(View view, float cx, float cy, (float, float, float) c)
    {
        Dot(view, cx - .5f, cy - .5f, c); Dot(view, cx + .5f, cy - .5f, c);
        Dot(view, cx - .5f, cy + .5f, c); Dot(view, cx + .5f, cy + .5f, c);
    }

    private void Shine(View view, float cx, float cy, int radius, float r, float g, float b, float k)
    {
        for (var j = -radius; j <= radius; j++)
        for (var i = -radius; i <= radius; i++)
        {
            int x = (int)cx + i, y = (int)cy + j;
            var f = 1 - MathF.Sqrt(i * i + j * j) / radius;
            if (f <= 0 || !view.Inside(x, y)) continue;
            var (px, py) = view.At(x, y);
            lit.Add(px, py, r * f * f * k, g * f * f * k, b * f * f * k);
        }
    }

    // ---------- 1P ----------

    private static readonly View Whole = new(0, false);

    private void DrawSolo()
    {
        var tin = tins[0];
        var shakeX = shake > .1f ? (step / 2 % 2 == 0 ? 1 : -1) : 0;
        var build = Phase == TurnoverPhase.Intro ? Math.Min(1, PhaseSteps / 45f) : 1;
        DrawTin(Whole, tin, 32 + shakeX, 32, 1, build);
        if (tin.RewindGlow > 0)
            for (var y = step % 3; y < 64; y += 3)
            for (var x = 0; x < 64; x++)
                lit.Add(x, y, 0, .04f * (float)tin.RewindGlow, .16f * (float)tin.RewindGlow);
        if (tin.Beat == Beat.Dead) Wash(.8f, .05f, .08f, .22f * (1 - tin.Progress));
        // Along the top edge: sweets to go, and the cherry. Along the bottom: turns, against par.
        var d = new Surface(lit, Whole);
        for (var i = 0; i < tin.Now.SweetsLeft; i++) d.DrawRectangle(2 + i * 4, 0, 3, 1, Pink);
        d.DrawRectangle(59, 0, 3, 1, tin.Now.Cherry ? Gold : Color.FromArgb(50, 40, 20));
        var pips = Math.Max(tin.Room.Par, tin.Now.Turns);
        for (var i = 0; i < Math.Min(pips, 15); i++)
            d.DrawRectangle(2 + i * 4, 63, 3, 1, i >= tin.Now.Turns ? Dull : i < tin.Room.Par ? Mint : Red);

        if (Phase == TurnoverPhase.Intro)
        {
            Band(20, 24);
            Text(22, Gold, $"{RoomIndex % Rooms.PerKitchen + 1}/{Rooms.PerKitchen}");
            Text(29, Silver, tin.Room.Name);
            if (RoomIndex == 0)
            {
                // The one lesson, in the buttons' own colours.
                TinyFont.Draw(d, 3, 37, BlueLit, "<TURN");
                TinyFont.Draw(d, 27, 37, Red, "HOP");
                TinyFont.Draw(d, 43, 37, GreenLit, "TURN>");
            }
            else Text(37, Mint, $"PAR {tin.Room.Par}");
        }
        else if (Phase == TurnoverPhase.Clear && PhaseSteps > StarsAt - 10)
        {
            var k = Math.Min(1, (PhaseSteps - StarsAt + 10) / 12f);
            for (var y = 0; y < 64; y++) for (var x = 0; x < 64; x++) lit.Shade(x, y, 1 - .82f * k);
            for (var i = 0; i < 3; i++)
            {
                var age = PhaseSteps - StarsAt - i * StarEvery;
                Star(13 + i * 19, 20, (gained >> i & 1) != 0 && age >= 0, age);
            }
            Text(32, (gained & ParStar) != 0 ? Mint : Silver, $"TURNS {tin.Now.Turns}/{tin.Room.Par}");
            Text(40, Gold, score.ToString());
            TinyFont.Draw(d, 5, 53, GreenLit, "NEXT");
            TinyFont.Draw(d, 40, 53, BlueLit, "AGAIN");
        }
        else if (Phase == TurnoverPhase.Over)
        {
            for (var y = 0; y < 64; y++) for (var x = 0; x < 64; x++) lit.Shade(x, y, .16f);
            var kitchen = RoomIndex / Rooms.PerKitchen;
            var words = Rooms.Kitchens[kitchen].Split(' ');
            Text(words.Length > 1 ? 10 : 14, Silver, words[0]);
            if (words.Length > 1) Text(17, Silver, words[1]);
            Text(27, Gold, "ALL BAKED");
            Text(38, Mint, $"{KitchenStars(kitchen)}/24 STARS");
            if (kitchen + 1 < Rooms.Kitchens.Length)
                Text(49, Open(kitchen + 1) ? Pink : Dull, Open(kitchen + 1) ? "NEXT IS OPEN" : $"{StarsToOpen} TO OPEN");
        }
    }

    private void Band(int y, int h)
    {
        for (var j = y; j < y + h; j++) for (var x = 0; x < 64; x++) lit.Shade(x, j, .10f);
        for (var x = 0; x < 64; x++) { lit.Set(x, y, .30f, .27f, .40f); lit.Set(x, y + h - 1, .30f, .27f, .40f); }
    }

    private void Text(int y, Color c, string s) => TinyFont.DrawCentered(new Surface(lit, Whole), 32, y, c, s);

    private void Wash(float r, float g, float b, float a)
    {
        for (var y = 0; y < 64; y++) for (var x = 0; x < 64; x++) lit.Mix(x, y, r, g, b, a);
    }

    private static readonly string[] StarShape = { "....#....", "...###...", "#########", ".#######.", "..#####..", ".###.###.", ".#.....#." };

    private void Star(int cx, int cy, bool on, int age)
    {
        var pop = on && age < 10 ? 1.6f - age * .06f : 1;
        for (var j = 0; j < 7; j++)
        for (var i = 0; i < 9; i++)
        {
            if (StarShape[j][i] != '#') continue;
            if (on) lit.Set(cx - 4 + i, cy - 3 + j, 1f * pop, (.80f - j * .05f) * pop, .18f * pop);
            else lit.Set(cx - 4 + i, cy - 3 + j, .10f, .09f, .14f);
        }
    }

    // ---------- The picker ----------

    private void DrawPick(int kitchen)
    {
        var open = Open(kitchen);
        // A braced beam across the top and bottom, the same steel as the tins.
        for (var x = 0; x < 64; x++)
        for (var j = 0; j < 5; j++)
        {
            int i = (x + 3) % 5, e = j;
            var k = j is 0 ? .62f : j is 4 ? .30f : i is 0 or 4 ? .17f : i == 2 && e == 2 ? .90f : i == e || i + e == 4 ? .66f : .02f;
            var sheen = MathF.Pow(Wave(x * .09 - step * .03), 8) * .3f;
            foreach (var y in new[] { j, 59 + j })
            {
                var (mr, mg, mb) = Steel(k > .1f ? k + sheen : k);
                lit.Set(x, y, mr, mg, mb);
            }
        }
        Text(8, open ? Silver : Dull, Rooms.Kitchens[kitchen]);
        for (var i = 0; i < Rooms.PerKitchen; i++)
        {
            int index = kitchen * Rooms.PerKitchen + i, x = 4 + i % 4 * 14, y = 17 + i / 4 * 15;
            var here = index == pickRoom;
            var glow = here ? .55f + .35f * Wave(step * .12) : .16f;
            for (var b = 0; b < 14; b++)
            for (var a = 0; a < 14; a++)
            {
                if (a is > 0 and < 13 && b is > 0 and < 13) { lit.Shade(x + a, y + b, .4f); continue; }
                lit.Set(x + a, y + b, glow * .86f, glow * .8f, glow * 1.04f);
            }
            TinyFont.DrawCentered(new Surface(lit, Whole), x + 7, y + 3, !open ? Dull : here ? Color.White : Silver, $"{i + 1}");
            for (var s = 0; s < 3; s++)
            {
                var on = Count(stars[index]) > s;
                for (var a = 0; a < 2; a++) lit.Set(x + 3 + s * 3 + a, y + 10, on ? 1 : .12f, on ? .72f : .11f, on ? .15f : .17f);
            }
        }
        Text(50, open ? Gold : Red, open ? $"{KitchenStars(kitchen)}/24" : $"NEEDS {StarsToOpen - KitchenStars(kitchen - 1)} MORE");
        var dsp = new Surface(lit, Whole, .4f + .5f * Wave(step * .08));
        if (kitchen > 0) TinyFont.Draw(dsp, 2, 50, Silver, "<");
        if (kitchen < Rooms.Kitchens.Length - 1) TinyFont.Draw(dsp, 59, 50, Silver, ">");
    }

    // ---------- The race: a half each ----------

    private void DrawHalf(View view, TinPlay tin)
    {
        var build = Phase == TurnoverPhase.Intro ? Math.Min(1, PhaseSteps / 45f) : 1;
        DrawTin(view, tin, 47, 15, .5f, build);
        var d = new Surface(lit, view);
        var mine = view.Seat == 0 ? Pink : Mint;
        TinyFont.Draw(d, 3, 3, mine, view.Seat == 0 ? "P1" : "P2");
        for (var i = 0; i < RaceTarget; i++) d.DrawRectangle(14 + i * 5, 4, 3, 3, i < wins[view.Seat] ? Gold : Color.FromArgb(36, 32, 48));
        if (Phase == TurnoverPhase.Intro)
        {
            var left = 3 - (PhaseSteps - 30) / 60;
            if (PhaseSteps < 30) TinyFont.Draw(d, 3, 14, Silver, $"ROUND{round}");
            else TinyFont.Draw(d, 11, 12, Gold, left.ToString(), 2);
            return;
        }
        if (Phase == TurnoverPhase.Play)
        {
            for (var i = 0; i < tin.Now.SweetsLeft; i++) d.DrawRectangle(3 + i * 4, 12, 3, 3, Pink);
            TinyFont.Draw(d, 3, 19, RaceSecondsLeft <= 10 && step / 15 % 2 == 0 ? Red : Dull, RaceSecondsLeft.ToString());
            if (tin.Beat == Beat.Dead) TinyFont.Draw(d, 3, 25, Red, "OOPS");
            return;
        }
        var won = Phase == TurnoverPhase.RoundOver && winner == view.Seat;
        TinyFont.Draw(d, 3, 14, won ? Gold : Dull, winner < 0 ? "EVEN" : won ? "YOURS!" : "THEIRS");
    }

    // ---------- Sparks and sounds ----------

    private void ClearEffects()
    {
        sparks.Clear();
        shake = 0;
        sweetsInARow = 0;
    }

    private void UpdateEffects()
    {
        shake = Math.Max(0, shake - .08f);
        for (var i = sparks.Count - 1; i >= 0; i--)
        {
            var s = sparks[i];
            s.X += s.Dx;
            s.Y += s.Dy;
            s.Dy += .018f;
            if (--s.Life <= 0) sparks.RemoveAt(i);
        }
        if (Phase == TurnoverPhase.Clear && !race && PhaseSteps < 60 && PhaseSteps % 12 == 0)
            Burst(0, 10 + random.Next(44), 10 + random.Next(36), 10, PhaseSteps % 24 == 0 ? Gold : Pink, .6f);
    }

    private void Burst(int seat, float x, float y, int count, Color c, float speed)
    {
        for (var i = 0; i < count && sparks.Count < 140; i++)
        {
            var a = random.NextDouble() * Math.PI * 2;
            var v = speed * (.4 + random.NextDouble() * .7);
            var life = 14 + random.Next(16);
            sparks.Add(new Spark { X = x, Y = y, Dx = (float)(Math.Cos(a) * v), Dy = (float)(Math.Sin(a) * v) - .1f, Life = life, Max = life, C = c, Seat = seat });
        }
    }

    private void DrawSparks()
    {
        foreach (var s in sparks)
        {
            var view = new View(s.Seat, race);
            int x = (int)s.X, y = (int)s.Y;
            if (!view.Inside(x, y)) continue;
            var (px, py) = view.At(x, y);
            var k = s.Life / s.Max;
            lit.Add(px, py, s.C.R / 255f * k, s.C.G / 255f * k, s.C.B / 255f * k);
        }
    }

    private void React(int seat, TinEvent e)
    {
        float x = race ? 47 - 15 + (e.X + .5f) * 2.5f : 2 + (e.X + .5f) * Cell, y = race ? (e.Y + .5f) * 2.5f : 2 + (e.Y + .5f) * Cell;
        var small = race ? .5f : 1;
        switch (e.Kind)
        {
            case TinEventKind.Step: Sfx.PlayVaried(Sfx.Step, .6f); break;
            case TinEventKind.Push: Sfx.Play(Sfx.Scrape); break;
            case TinEventKind.Hop: Sfx.Play(Sfx.Jump, .7f); break;
            case TinEventKind.Turn: Sfx.Play(Sfx.Whoosh); Sfx.Play(Sfx.Clang, .35f, .6f); break;
            case TinEventKind.Land: Sfx.Play(Sfx.Land); Burst(seat, x, y + 2 * small, 3, Dull, .2f); break;
            case TinEventKind.CubeLand:
                Sfx.Play(Sfx.Thud, .8f);
                Burst(seat, x, y + 2 * small, 5, Color.FromArgb(230, 205, 160), .3f);
                shake = Math.Max(shake, .45f);
                break;
            case TinEventKind.Sweet:
                sweetsInARow = step - lastSweetAt < 120 ? Math.Min(sweetsInARow + 1, 6) : 0;
                lastSweetAt = step;
                Sfx.Play(Sfx.Pickup, 1, 1 + sweetsInARow * .12f);
                Burst(seat, x, y, race ? 6 : 12, Pink, .5f * small);
                break;
            case TinEventKind.Cherry: Sfx.Play(Sfx.PowerUp); Burst(seat, x, y, race ? 8 : 18, Gold, .6f * small); break;
            case TinEventKind.Squashed: Sfx.Play(Sfx.Hit); Sfx.Play(Sfx.Miss); Burst(seat, x, y, 8, Pink, .4f); break;
            case TinEventKind.Singed: Sfx.Play(Sfx.Hurt); Burst(seat, x, y, 10, Color.FromArgb(255, 120, 30), .4f); break;
            case TinEventKind.Rewind: Sfx.Play(Sfx.Tick, .8f, .8f); break;
            case TinEventKind.Cleared: if (!race) Sfx.Play(Sfx.Clear); break;
        }
    }
}
