using System.Drawing;
using Core.Display;
using Core.Fonts;
using Rivetrun.Bits;

namespace Rivetrun;

// Effects and drawing. The act is 56 rows under an 8-row strip of hearts, lives, bolts, the Overdrive
// meter and the weapon. Everything is drawn into a 64x64 buffer first (sparks add light on top), then the
// buffer goes to the panel. The colours are kept dim: a typical frame averages about 32 of 255.
public partial class RivetrunGame
{
    private static Color C(int r, int g, int b) => Color.FromArgb(Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255));
    private static Color Scale(Color c, float k) => C((int)(c.R * k), (int)(c.G * k), (int)(c.B * k));

    private static readonly Color Brass = C(233, 176, 67), Gold = C(255, 200, 60), BoltGold = C(240, 200, 70), Mint = C(90, 230, 120);
    private static readonly Color Fur = C(150, 95, 50), FurDark = C(90, 55, 28), Belly = C(235, 205, 150), Goggle = C(60, 210, 220), Gun = C(175, 175, 190);
    private static readonly Color RustLight = C(200, 90, 30), SpreadTeal = C(60, 220, 220), BounceMagenta = C(230, 90, 200);
    private static readonly Color ShellBrass = C(205, 145, 50), BeeYellow = C(240, 205, 40), TurretEye = C(220, 35, 35);

    private static Color CrateRim(byte t) => t switch { Tile.BoltCrate => C(200, 140, 40), Tile.SpreadCrate => C(40, 170, 170), _ => C(190, 60, 165) };

    // Nib, 5x6 facing right: b fur, d dark fur, c belly, g goggles, k rivet gun. Four leg rows: stand, run, run, air.
    private static readonly string[] NibTop = { "..bb.", ".bbgg", ".bbcc", "dbbkk", ".bbb." };
    private static readonly string[] NibLegs = { ".d.d.", "d...d", ".dd..", ".d..d" };
    private static readonly string[] Snail = { ".ss.", "sdss", "ssds", "bbbb" };

    private readonly List<Spark> sparks = new();
    private readonly Color[] buf = new Color[64 * 64];
    private string bannerText = "";
    private Color bannerColor = Color.White;
    private int bannerLeft, shake;

    /// <summary>The mean brightness of the last frame drawn, 0 to 255, for the power checks.</summary>
    public float LastBrightness { get; private set; }

    private void Banner(string text, int ticks, Color c)
    {
        bannerText = text;
        bannerLeft = ticks;
        bannerColor = c;
    }

    private float Rand(float a, float b) => a + (float)rng.NextDouble() * (b - a);

    private void Burst(float x, float y, int n, Color c, float speed = 1, int life = 24, float grav = .08f)
    {
        for (var i = 0; i < n && sparks.Count < 300; i++)
        {
            var a = Rand(0, MathF.PI * 2);
            var s = (.3f + Rand(0, 1)) * speed;
            sparks.Add(new Spark { X = x, Y = y, Vx = MathF.Cos(a) * s, Vy = MathF.Sin(a) * s - .4f * speed, Life = (int)(life * Rand(.6f, 1)), Max = life, C = c, Grav = grav });
        }
    }

    private void UpdateEffects()
    {
        foreach (var q in sparks)
        {
            q.X += q.Vx;
            q.Y += q.Vy;
            q.Vy += q.Grav;
            q.Vx *= .97f;
            q.Life--;
        }
        sparks.RemoveAll(q => q.Life <= 0);
        if (shake > 0) shake--;
        if (bannerLeft > 0) bannerLeft--;
        var n = Nib;
        if (Phase == Phase.Play && n.Over && tick % 3 == 0) Burst(n.X + (n.Face > 0 ? 0 : 4), n.Y + 2 + Rand(0, 3), 1, C(255, 170, 40), .3f, 10, 0);
    }

    // ---------- The buffer ----------

    private int camX, shakeY;

    private void Put(int x, int y, Color c, int clipTop = Yard.Top)
    {
        if (x < 0 || x >= 64 || y < clipTop || y >= 64) return;
        buf[y * 64 + x] = c;
    }

    private void Add(int x, int y, Color c, float a)
    {
        if (x < 0 || x >= 64 || y < Yard.Top || y >= 64) return;
        var o = buf[y * 64 + x];
        buf[y * 64 + x] = C(o.R + (int)(c.R * a), o.G + (int)(c.G * a), o.B + (int)(c.B * a));
    }

    /// <summary>Puts a pixel at world coordinates.</summary>
    private void W(float wx, float wy, Color c) => Put((int)MathF.Round(wx) - camX, (int)MathF.Round(wy) + Yard.Top + shakeY, c);

    public void Draw(IDisplay display)
    {
        var shakeX = shake > 0 ? (int)MathF.Round(Rand(-.5f, .5f) * MathF.Min(4, shake * .5f)) : 0;
        shakeY = shake > 0 ? (int)MathF.Round(Rand(-.5f, .5f) * MathF.Min(3, shake * .4f)) : 0;
        camX = (int)MathF.Round(CamX) - shakeX;
        DrawSky();
        DrawTiles();
        DrawMarkers();
        DrawFoes();
        DrawShots();
        DrawNib();
        foreach (var q in sparks) Add((int)MathF.Round(q.X) - camX, (int)MathF.Round(q.Y) + Yard.Top + shakeY, q.C, MathF.Min(1, q.Life / (float)q.Max * 1.4f));
        DrawHud();
        long sum = 0;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var c = buf[y * 64 + x];
            sum += c.R + c.G + c.B;
            display.SetPixel(x, y, c);
        }
        LastBrightness = sum / (64f * 64 * 3);
        DrawText(display);
    }

    private void DrawSky()
    {
        for (var y = Yard.Top; y < 64; y++)
        {
            var f = (y - Yard.Top) / 56f;
            var c = C((int)(14 + 26 * f), (int)(9 + 9 * f), (int)(26 - 12 * f));
            for (var x = 0; x < 64; x++) buf[y * 64 + x] = c;
        }
        // A low sun, far away, drifting slowly.
        var sx = 46 - (int)(camX * .03f) % 90;
        for (var y = -5; y <= 5; y++)
        for (var x = -5; x <= 5; x++)
            if (x * x + y * y <= 26) Put(sx + x, 34 + y + Yard.Top, C(70, 32, 18));
        // Two ridges of scrap, the far one moving at a quarter of the speed, the near one at half.
        for (var x = 0; x < 64; x++)
        {
            float f1 = x + camX * .25f, f2 = x + camX * .5f;
            var h1 = 14 + 5 * MathF.Sin(f1 * .07f) + 3 * MathF.Sin(f1 * .21f + 1) + ((int)(f1 * 13) % 7 == 0 ? 2 : 0);
            var h2 = 8 + 4 * MathF.Sin(f2 * .05f + 2) + 2 * MathF.Sin(f2 * .3f) + ((int)f2 % 11 < 2 ? 3 : 0);
            for (var y = 0; y < h1; y++) Put(x, 63 - y, C(30, 20, 30));
            for (var y = 0; y < h2; y++) Put(x, 63 - y, C(40, 26, 26));
            if ((int)f2 % 23 == 5 && (tick >> 4) % 3 != 0) Put(x, 63 - (int)h2 + 2, C(120, 70, 20));
        }
    }

    private void DrawTiles()
    {
        var tx0 = (int)MathF.Floor(camX / (float)T) - 1;
        for (var tx = tx0; tx < tx0 + 18; tx++)
        for (var ty = 0; ty < R; ty++)
        {
            var t = Yard[tx, ty];
            if (t == Tile.Empty) continue;
            for (var y = 0; y < 4; y++)
            for (var x = 0; x < 4; x++)
            {
                var c = TilePixel(t, tx, ty, x, y);
                if (c is { } col) W(tx * T + x, ty * T + y, col);
            }
        }
    }

    private Color? TilePixel(byte t, int tx, int ty, int x, int y)
    {
        switch (t)
        {
            case Tile.Metal or Tile.BeltLeft or Tile.BeltRight:
            {
                var topEdge = !Yard.Solid(tx, ty - 1) && y == 0;
                var v = (tx * 7 + ty * 13) % 3 * 4;
                if (t != Tile.Metal && y == 0)
                {
                    var phase = t == Tile.BeltLeft ? tick >> 2 : -(tick >> 2);
                    return ((x + tx * 4 + phase) & 3) == 0 ? C(200, 150, 40) : C(70, 66, 76);
                }
                if (topEdge) return C(118, 112, 126);
                if (x == 1 && y == 2 && (tx + ty) % 2 == 0) return C(86, 82, 96);
                return C(52 + v, 48 + v, 58 + v);
            }
            case Tile.Plank:
                return y == 0 ? C(150, 92, 40) : y == 1 ? C(80, 48, 22) : null;
            case Tile.Spikes:
                if (y == 1 && (x == 1 || x == 3)) return C(210, 210, 225);
                return y >= 2 ? C(130, 130, 145) : null;
            case Tile.Spring:
            {
                var squash = Nib.SpringT > 24 && MathF.Abs(Nib.X + 2 - (tx * T + 2)) < 8 ? 1 : 0;
                if (y == 3) return C(90, 90, 100);
                if (y == squash) return C(240, 200, 60);
                return y > squash && (x + y) % 2 == 1 ? C(210, 60, 40) : null;
            }
            case Tile.BoltCrate or Tile.SpreadCrate or Tile.BounceCrate:
            {
                var rim = CrateRim(t);
                if (x == 0 || y == 0 || x == 3 || y == 3) return rim;
                return x == y || x == 3 - y ? Scale(rim, .6f) : Scale(rim, .3f);
            }
            case Tile.Rust:
            {
                var n = (tx * 31 + ty * 17 + x * 5 + y * 3) % 9;
                return n == 0 ? C(90, 34, 14) : n == 1 ? C(190, 90, 40) : C(140, 58, 24);
            }
            case Tile.Bolt:
                if (x is 0 or 3 || y is 0 or 3) return null;
                return ((tick >> 3) + tx) % 6 == 0 && x == 1 && y == 1 ? C(255, 250, 210) : C(230, 185, 60);
        }
        return null;
    }

    private void DrawMarkers()
    {
        var ground = (R - 2) * T;
        foreach (var c in Yard.Checkpoints.Skip(1))
        {
            for (var y = 1; y < 8; y++) W(c * T + 1, ground - y, C(120, 120, 135));
            var flag = Checkpoint >= c ? C(60, 220, 100) : C(190, 40, 40);
            W(c * T + 2, ground - 7, flag);
            W(c * T + 3, ground - 7, flag);
            W(c * T + 2, ground - 6, flag);
        }
        // The exit sign: two posts, a blinking bar and an arrow.
        var ex = Yard.ExitX * T;
        var on = C(80, 240, 120);
        for (var y = 1; y <= 12; y++)
        {
            W(ex - 1, ground - y, C(120, 120, 135));
            W(ex + 8, ground - y, C(120, 120, 135));
        }
        for (var x = -1; x <= 8; x++) W(ex + x, ground - 12, (tick >> 3) % 2 == 0 ? on : C(40, 130, 70));
        for (var i = 0; i < 3; i++) W(ex + 2 + i, ground - 9, on);
        W(ex + 4, ground - 10, on);
        W(ex + 4, ground - 8, on);
    }

    private void DrawFoes()
    {
        foreach (var f in Foes)
        {
            if (!f.Alive || f.X - camX < -8 || f.X - camX > 72) continue;
            var flash = f.Hurt > 0 && f.Hurt % 2 == 1;
            float X = MathF.Round(f.X), Y = MathF.Round(f.Y);
            switch (f.Kind)
            {
                case FoeKind.Snail:
                {
                    var right = f.Vx > 0;
                    var shell = flash ? Color.White : ShellBrass;
                    for (var y = 0; y < 4; y++)
                    for (var x = 0; x < 4; x++)
                    {
                        var ch = Snail[y][x];
                        if (ch == '.') continue;
                        W(X + (right ? x : 3 - x), Y + y, ch == 's' ? shell : ch == 'd' ? C(110, 70, 25) : C(140, 140, 155));
                    }
                    W(X + (right ? 3 : 0), Y + 2, C(230, 230, 240));
                    if ((f.T >> 3) % 2 == 1) W(X + 1, Y - 1, C(200, 200, 210)); // the wind-up key
                    break;
                }
                case FoeKind.Bee:
                {
                    var wing = (f.T >> 1) % 2 == 1 ? C(200, 220, 255) : C(110, 120, 150);
                    W(X, Y + 1, flash ? Color.White : BeeYellow);
                    W(X + 1, Y + 1, C(40, 30, 20));
                    W(X + 2, Y + 1, BeeYellow);
                    W(X + 1, Y, wing);
                    W(X + 2, Y, wing);
                    W(X + 1, Y + 2, BeeYellow);
                    break;
                }
                default:
                {
                    var body = flash ? Color.White : C(80, 80, 95);
                    for (var y = 1; y < 4; y++)
                    for (var x = 0; x < 4; x++)
                        W(X + x, Y + y, y == 3 ? C(55, 55, 65) : body);
                    var eye = f.Cd < 20 && (f.T >> 1) % 2 == 1 ? C(255, 120, 90) : TurretEye;
                    var right = f.Face > 0;
                    W(X + (right ? 2 : 1), Y + 1, eye);
                    W(X + (right ? 4 : -1), Y + 1, C(150, 150, 165));
                    W(X + (right ? 3 : 0), Y + 1, C(150, 150, 165));
                    W(X + 1, Y, body);
                    W(X + 2, Y, body);
                    break;
                }
            }
        }
    }

    private void DrawShots()
    {
        foreach (var s in Shots)
        {
            var c = s.Kind switch { Weapon.Spread => C(80, 230, 230), Weapon.Bounce => C(240, 90, 210), _ => s.Pierce ? C(255, 210, 80) : C(255, 235, 170) };
            W(s.X, s.Y, c);
            if (s.Kind != Weapon.Bounce) W(s.X - MathF.Sign(s.Vx), s.Y - (MathF.Abs(s.Vy) > .5f ? MathF.Sign(s.Vy) : 0), Scale(c, .45f));
        }
        foreach (var p in Pellets) W(p.X, p.Y, (tick >> 2) % 2 == 0 ? C(255, 70, 50) : C(255, 160, 60));
    }

    private void DrawNib()
    {
        if (Phase is Phase.Dead or Phase.Over) return;
        var n = Nib;
        if (n.Over || n.DashT > 0)
            for (var i = 1; i < n.Trail.Count; i++)
            {
                var (tx, ty, tf) = n.Trail[i];
                var a = (1 - i / 6f) * .6f;
                DrawNibAt(tx, ty, tf, 0, Scale(n.Over ? C(255, 140, 20) : C(200, 220, 255), a));
            }
        var legs = !n.Ground ? 3 : MathF.Abs(n.Vx) < .1f ? 0 : 1 + (int)n.Anim % 2;
        if (!(n.Inv > 0 && (tick >> 2) % 2 == 1)) DrawNibAt(n.X, n.Y, n.Face, legs, null);
    }

    private void DrawNibAt(float px, float py, int face, int legs, Color? tint)
    {
        int X = (int)MathF.Round(px), Y = (int)MathF.Round(py);
        for (var y = 0; y < 6; y++)
        {
            var row = y < 5 ? NibTop[y] : NibLegs[legs];
            for (var x = 0; x < 5; x++)
            {
                var ch = row[x];
                if (ch == '.') continue;
                var sx = face > 0 ? X - 1 + x : X + 4 - x;
                var c = tint ?? ch switch { 'b' => Fur, 'd' => FurDark, 'c' => Belly, 'g' => Goggle, _ => Gun };
                W(sx, Y + y, c);
            }
        }
    }

    // ---------- HUD and text ----------

    private void DrawHud()
    {
        var n = Nib;
        for (var y = 0; y < Yard.Top; y++)
        {
            var c = y == 7 ? C(46, 30, 34) : C(12, 9, 16);
            for (var x = 0; x < 64; x++) buf[y * 64 + x] = c;
        }
        string[] heart = { "#.#", "###", ".#." };
        for (var i = 0; i < Nib.StartHearts; i++)
        for (var y = 0; y < 3; y++)
        for (var x = 0; x < 3; x++)
            if (heart[y][x] == '#') Put(1 + i * 4 + x, 2 + y, i < n.Hearts ? C(230, 40, 60) : C(60, 18, 24), 0);
        Put(18, 2, C(230, 185, 60), 0);
        Put(19, 2, C(230, 185, 60), 0);
        Put(18, 3, C(230, 185, 60), 0);
        Put(19, 3, C(160, 120, 40), 0);
        var fill = (int)MathF.Round(n.Od * 15);
        var hot = n.Over && (tick >> 2) % 2 == 1;
        for (var x = 0; x < 15; x++)
        for (var y = 2; y < 5; y++)
            Put(34 + x, y, x < fill ? hot ? C(255, 240, 150) : C(200 + x * 3, 80 + x * 8, 20) : C(34, 24, 26), 0);
        var wc = WeaponColor(n.Weapon);
        for (var y = 2; y < 5; y++)
        for (var x = 0; x < 3; x++)
            Put(51 + x, y, wc, 0);
    }

    private static Color WeaponColor(Weapon w) => w switch { Weapon.Spread => SpreadTeal, Weapon.Bounce => BounceMagenta, _ => C(220, 220, 230) };

    private void DrawText(IDisplay d)
    {
        var n = Nib;
        TinyFont.Draw(d, 13, 1, C(200, 130, 70), Math.Max(0, Lives).ToString());
        TinyFont.Draw(d, 21, 1, C(230, 185, 60), (Bolts % 1000).ToString("000"));
        if (n.Weapon != Weapon.Rivet) TinyFont.Draw(d, 56, 1, WeaponColor(n.Weapon), Math.Min(99, n.Ammo).ToString("00"));
        switch (Phase)
        {
            case Phase.Ready:
                Box(d, bannerLeft > 0 ? bannerText : "READY", 30, C(255, 220, 120));
                break;
            case Phase.Over:
                Box(d, "GAME OVER", 22, C(255, 90, 70));
                Box(d, Score.ToString(), 34, C(230, 185, 60));
                Box(d, "BOLTS " + Bolts, 46, C(200, 200, 220));
                break;
            case Phase.Clear:
                Box(d, "CLEAR!", 16, Mint);
                if (phaseT > 30) Box(d, Score.ToString(), 28, C(230, 185, 60));
                if (phaseT > 60) Box(d, "BONUS " + TimeBonus, 40, C(200, 200, 220));
                break;
            default:
                if (bannerLeft > 0) Box(d, bannerText, 14, bannerLeft < 15 && tick % 8 < 4 ? Scale(bannerColor, .55f) : bannerColor);
                break;
        }
    }

    /// <summary>Centred text on a dark box just big enough for it.</summary>
    private static void Box(IDisplay d, string text, int y, Color c)
    {
        var w = TinyFont.Width(text);
        var x = 32 - w / 2;
        for (var yy = y - 2; yy < y + 7; yy++)
        for (var xx = x - 2; xx < x + w + 2; xx++)
            if (xx is >= 0 and < 64 && yy is >= 0 and < 64) d.SetPixel(xx, yy, C(8, 6, 12));
        TinyFont.Draw(d, x, y, c, text);
    }
}
