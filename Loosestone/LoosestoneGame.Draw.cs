using System.Drawing;
using Core.Display;
using Core.Fonts;
using Loosestone.Bits;

namespace Loosestone;

// Effects and drawing. Each seat draws into its own window: the whole 64x64 screen in 1P, or a 32x64 half
// in the race (player 2's half turned round to face them). The top 8 rows of a window are its HUD; under
// them the cave scrolls by, 4x4 LEDs a cell. Things that moved this step slide across from their old cell.
public partial class LoosestoneGame
{
    public const int Top = 8, ViewH = 64 - Top;

    /// <summary>A pixel of debris or sparkle, in cave pixels.</summary>
    private sealed class Mote
    {
        public Mote(float x, float y, float vx, float vy, int color, int life, float gravity)
        {
            X = x; Y = y; Vx = vx; Vy = vy; Color = color; Life = Max = life; Gravity = gravity;
        }
        public float X, Y, Vx, Vy, Gravity;
        public int Color, Life, Max;
    }

    /// <summary>An expanding ring, in cave pixels.</summary>
    private sealed class Spread
    {
        public Spread(float x, float y, float max, int color) { X = x; Y = y; MaxR = max; Color = color; }
        public float X, Y, R = 1, MaxR;
        public int Color;
    }

    private const int Back = 0x150d09, BackSpeck = 0x26180f, DirtA = 0x8b5631, DirtB = 0x74462a, DirtC = 0xa56b3d;
    private const int DirtTop = 0xb98250, DirtUnder = 0x4a2a16, DirtSide = 0x5e361d;
    private const int SteelHi = 0x7a8494, SteelMid = 0x566070, SteelLo = 0x343a45, Rivet = 0x9aa4b2;
    private const int BrickHi = 0xc4583a, BrickMid = 0xa8432c, Mortar = 0x55200f;
    private const int StoneA = 0xa39a90, StoneB = 0xe8e2d8, StoneC = 0x6a625a, Dust = 0x8a7a6c;
    private const int GemLight = 0xb8fff0, GemMid = 0x3fe0c5, GemDark = 0x15978a;
    private const int Timber = 0xe0a048, Post = 0xa8692a, PostDark = 0x7a4a1c;
    private const int Helmet = 0xffc21a, LampHot = 0xfffbd0, Skin = 0xf2b48c, Eye = 0x2a160c, Boots = 0x6b4426;
    private const int Suit1 = 0x3d6bff, Suit2 = 0x2fc95a, BugGlow = 0x7dff4a, Lamp = 0xffd23f, Fuse = 0xff3b30;
    private const int HudBack = 0x0f0907, HudLine = 0x3a2416, Warn = 0xff6a4a;

    private readonly Random fx = new();
    private int[] buf = new int[64 * 64];

    private float Rand(float min, float max) => min + (float)fx.NextDouble() * (max - min);

    private static int Hash(int a, int b)
    {
        var h = (uint)(a * 73856093 ^ b * 19349663);
        h = (h ^ (h >> 13)) * 1274126177u;
        return (int)((h ^ (h >> 16)) & 0x7fffffff);
    }

    private static int Mix(int a, int b, float t)
    {
        int r = (a >> 16) & 255, g = (a >> 8) & 255, l = a & 255;
        r += (int)((((b >> 16) & 255) - r) * t);
        g += (int)((((b >> 8) & 255) - g) * t);
        l += (int)(((b & 255) - l) * t);
        return (r << 16) | (g << 8) | l;
    }

    private (int W, int H) View(Seat s) => (Race ? 32 : 64, 64);

    // ---------- Effects ----------

    private static void UpdateEffects(Seat s)
    {
        foreach (var m in s.Motes)
        {
            m.Vy += m.Gravity;
            m.X += m.Vx;
            m.Y += m.Vy;
            m.Life--;
        }
        s.Motes.RemoveAll(m => m.Life <= 0);
        foreach (var r in s.Rings) r.R += 0.6f;
        s.Rings.RemoveAll(r => r.R > r.MaxR);
        if (s.Shake > 0) s.Shake--;
        if (s.Flash > 0) s.Flash--;
        if (s.Banner > 0) s.Banner--;
        if (s.HudFlash > 0) s.HudFlash--;
    }

    private void Arrival(Seat s)
    {
        float x = s.Cave.StartX * 4 + 2, y = s.Cave.StartY * 4 + 2;
        s.Rings.Add(new(x, y, 10, 0xffffff));
        for (var k = 0; k < 10; k++) s.Motes.Add(new(x, y, Rand(-0.8f, 0.8f), Rand(-0.8f, 0.8f), k % 2 == 0 ? Helmet : 0xffffff, 16, 0));
    }

    private void Crumbs(Seat s, int cx, int cy)
    {
        for (var k = 0; k < 4; k++)
            s.Motes.Add(new(cx * 4 + Rand(0, 4), cy * 4 + Rand(0, 4), Rand(-0.6f, 0.6f), Rand(-0.9f, 0), k % 2 == 0 ? DirtC : 0x6b4226, 10 + (int)Rand(0, 8), 0.08f));
    }

    private void Blast(Seat s, float x, float y, bool gems)
    {
        var pal = gems ? new[] { 0xffffff, GemMid, GemLight, Lamp } : new[] { 0xffffff, Lamp, 0xff8a2a, 0xff4a1a, Dust };
        for (var k = 0; k < 28; k++)
            s.Motes.Add(new(x + Rand(-4, 4), y + Rand(-4, 4), Rand(-1.3f, 1.3f), Rand(-1.9f, 0.7f), pal[k % pal.Length], 16 + (int)Rand(0, 20), 0.06f));
        s.Rings.Add(new(x, y, 12, gems ? GemMid : Lamp));
        s.Shake = Math.Max(s.Shake, 10);
        s.Flash = Math.Max(s.Flash, 5);
    }

    private void FollowCamera(Seat s)
    {
        var c = s.Cave;
        if (c.Dead || c.Hidden) return;
        var (vw, _) = View(s);
        var f = s.Phase == Phase.Play ? Math.Min(1, (s.Sub + 1) / (float)StepEvery) : 1;
        var k = (1 - f) * 4;
        float px = c.MinerX * 4 - c.Mx[c.Mi] * k + 2, py = c.MinerY * 4 - c.My[c.Mi] * k + 2;
        var tx = Math.Clamp(px - vw / 2f, 0, Math.Max(0, c.W * 4 - vw));
        var ty = Math.Clamp(py - 28, 0, Math.Max(0, c.H * 4 - ViewH));
        s.CamX += (tx - s.CamX) * 0.12f;
        s.CamY += (ty - s.CamY) * 0.12f;
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay screen)
    {
        if (!Race)
        {
            Render(seats[0], 64);
            Blit(screen, 64, 0, false);
            return;
        }
        Render(seats[0], 32);
        Blit(screen, 32, 0, false);
        Render(seats[1], 32);
        Blit(screen, 32, 0, true);
    }

    private void Blit(IDisplay screen, int vw, int x0, bool turned)
    {
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < vw; x++)
        {
            var c = buf[y * vw + x];
            var color = Color.FromArgb((c >> 16) & 255, (c >> 8) & 255, c & 255);
            if (turned) screen.SetPixel(63 - x, 63 - y, color);
            else screen.SetPixel(x0 + x, y, color);
        }
    }

    private int vwNow;

    private void Px(float x, float y, int c)
    {
        int ix = (int)MathF.Round(x), iy = (int)MathF.Round(y);
        if (ix < 0 || ix >= vwNow || iy < Top || iy > 63) return;
        buf[iy * vwNow + ix] = c;
    }

    private void Hud(int x, int y, int c)
    {
        if (x >= 0 && x < vwNow && y >= 0 && y < 64) buf[y * vwNow + x] = c;
    }

    private bool OpenCell(Cave cave, int x, int y) => cave[x, y] is not (Cell.Dirt or Cell.Steel or Cell.Brick);

    /// <summary>A pixel of a cell that doesn't move, or -1 to show the empty cave behind it.</summary>
    private int StaticPixel(Cave? cave, Cell c, int tx, int ty, int px, int py, int i)
    {
        int wx = tx * 4 + px, wy = ty * 4 + py;
        switch (c)
        {
            case Cell.Empty:
                return Hash(wx, wy) % 23 == 0 ? BackSpeck : Back;
            case Cell.Dirt:
                if (cave != null)
                {
                    if (py == 0 && OpenCell(cave, tx, ty - 1)) return DirtTop;
                    if (py == 3 && OpenCell(cave, tx, ty + 1)) return DirtUnder;
                    if ((px == 0 && OpenCell(cave, tx - 1, ty)) || (px == 3 && OpenCell(cave, tx + 1, ty))) return DirtSide;
                }
                var h = Hash(wx, wy) % 7;
                return h == 0 ? DirtC : h < 3 ? DirtB : DirtA;
            case Cell.Steel:
                return px == 1 && py == 1 ? Rivet : px == 0 || py == 0 ? SteelHi : px == 3 || py == 3 ? SteelLo : SteelMid;
            case Cell.Brick:
                int rb = wy % 4, off = (wy / 4 % 2) * 2;
                return rb == 3 || (wx + off) % 4 == 3 ? Mortar : rb == 0 ? BrickHi : BrickMid;
            case Cell.Prop:
                if (py == 0 || py == 3) return px == 0 || px == 3 ? -1 : Timber;
                return px == 1 ? Post : px == 2 ? PostDark : -1;
            case Cell.Exit:
                if (cave == null || !cave.Open)
                    return (px is 1 or 2) && (py is 1 or 2) ? 0x1d2129 : px == 0 || py == 0 ? SteelHi : px == 3 || py == 3 ? SteelLo : SteelMid;
                if (px == 0 || py == 0 || px == 3 || py == 3)
                {
                    var k = py == 0 ? px : px == 3 ? 3 + py : py == 3 ? 9 - px : 12 - py;
                    return (k + (tick >> 2)) % 4 < 2 ? 0xffe14d : GemMid;
                }
                return (tick >> 3) % 2 == 1 ? GemMid : 0x0a1a18;
            case Cell.Charge:
                var low = cave != null && i >= 0 && cave.Timer[i] < 8;
                var red = low && tick % 6 < 3 ? 0xffffff : Fuse;
                if (py == 0) return px == 2 ? (tick % 4 < 2 ? 0xffffff : Lamp) : -1;
                if (px == 0 || px == 3) return -1;
                if (py == 1) return px == 1 ? red : 0x333333;
                return py == 2 ? red : 0xa82018;
            case Cell.Boom:
                var t = cave != null && i >= 0 ? cave.Timer[i] : 3;
                var hh = Hash(wx, wy + tick) % 4;
                if (t >= 4) return new[] { 0xffffff, 0xfff2a0, Lamp, 0xffa040 }[hh];
                if (t >= 2) return new[] { Lamp, 0xff8a2a, 0xff5a1a, 0xc8321a }[hh];
                return cave != null && cave.BoomResult(i) == Cell.Gem ? new[] { GemMid, GemLight, GemDark, 0xffffff }[hh] : new[] { 0x8a2a12, 0x401510, 0x5a2010, 0x2a0c08 }[hh];
        }
        return Back;
    }

    private static readonly int[][] StoneSprite =
    {
        new[] { -1, StoneA, StoneA, -1 }, new[] { StoneA, StoneB, StoneA, StoneC }, new[] { StoneA, StoneA, StoneC, StoneC }, new[] { -1, StoneC, StoneC, -1 },
    };

    private int[][]? Sprite(Cave? cave, Cell c, int i, int seat)
    {
        switch (c)
        {
            case Cell.Stone:
                return StoneSprite;
            case Cell.Gem:
                var w = (tick + i * 37) % 70 < 6 ? 0xffffff : GemLight;
                return new[] { new[] { -1, GemLight, GemMid, -1 }, new[] { GemLight, w, GemMid, GemDark }, new[] { GemMid, GemMid, GemDark, GemDark }, new[] { -1, GemMid, GemDark, -1 } };
            case Cell.Bug:
                var p = (MathF.Sin(tick * 0.15f + i) + 1) / 2;
                int g1 = Mix(0x9dff5a, 0xe4ffb0, p), g = 0x58c23a, d = 0x2f6e22;
                return (tick >> 2) % 2 == 0
                    ? new[] { new[] { -1, g, g, -1 }, new[] { g, g1, g1, g }, new[] { d, g1, g1, d }, new[] { -1, d, d, -1 } }
                    : new[] { new[] { g, -1, -1, g }, new[] { d, g1, g1, d }, new[] { g, g1, g1, g }, new[] { -1, d, d, -1 } };
            case Cell.Miner:
                var suit = seat == 0 ? Suit1 : Suit2;
                var stride = cave?.Stride ?? false;
                var rows = new[]
                {
                    new[] { -1, Helmet, Helmet, LampHot }, new[] { -1, Skin, Eye, -1 }, new[] { Skin, suit, suit, Skin },
                    stride ? new[] { Boots, -1, -1, Boots } : new[] { -1, Boots, Boots, -1 },
                };
                if (cave is { ReachShow: > 0 })
                {
                    rows[1] = new[] { -1, Skin, Eye, Skin };
                    rows[2] = new[] { -1, suit, suit, Skin };
                }
                return cave is { FacingX: < 0 } ? rows.Select(r => r.Reverse().ToArray()).ToArray() : rows;
        }
        return null;
    }

    private void Render(Seat s, int vw)
    {
        if (buf.Length != vw * 64) buf = new int[vw * 64];
        vwNow = vw;
        var cave = s.Cave;
        var f = s.Phase is Phase.Play or Phase.Dead ? Math.Min(1, (s.Sub + 1) / (float)StepEvery) : 1;
        var k = (1 - f) * 4;
        var sh = s.Shake > 0 ? Math.Min(2, s.Shake / 4f) : 0;
        int cx = (int)MathF.Round(s.CamX + Rand(-1, 1) * sh), cy = (int)MathF.Round(s.CamY + Rand(-1, 1) * sh);
        Array.Fill(buf, Back);
        int t0x = (int)MathF.Floor(cx / 4f) - 1, t0y = (int)MathF.Floor(cy / 4f) - 1, tw = vw / 4 + 3, th = ViewH / 4 + 3;

        for (var pass = 0; pass < 3; pass++)
        for (var ty = t0y; ty < t0y + th; ty++)
        for (var tx = t0x; tx < t0x + tw; tx++)
        {
            if (tx < 0 || ty < 0 || tx >= cave.W || ty >= cave.H) continue;
            var i = ty * cave.W + tx;
            var c = cave.G[i];
            var moving = c is Cell.Stone or Cell.Gem or Cell.Miner or Cell.Bug;
            float sx = tx * 4 - cx - cave.Mx[i] * k, sy = Top + ty * 4 - cy - cave.My[i] * k;
            if (pass == 0)
            {
                for (var py = 0; py < 4; py++)
                for (var px = 0; px < 4; px++)
                {
                    var col = moving ? -1 : StaticPixel(cave, c, tx, ty, px, py, i);
                    if (col < 0) col = StaticPixel(cave, Cell.Empty, tx, ty, px, py, i);
                    Px(tx * 4 - cx + px, Top + ty * 4 - cy + py, col);
                }
            }
            else if (pass == 1 && c == Cell.Bug)
            {
                // The glowbug lights the tunnel round it.
                float bx = sx + 2, by = sy + 2;
                for (var y = -7; y <= 7; y++)
                for (var x = -7; x <= 7; x++)
                {
                    var dist = MathF.Sqrt(x * x + y * y);
                    int X = (int)MathF.Round(bx + x), Y = (int)MathF.Round(by + y);
                    if (dist > 7 || X < 0 || X >= vw || Y < Top || Y > 63) continue;
                    buf[Y * vw + X] = Mix(buf[Y * vw + X], BugGlow, 0.28f * (1 - dist / 7));
                }
            }
            else if (pass == 2 && moving && !(c == Cell.Miner && cave.Hidden))
            {
                var sp = Sprite(cave, c, i, s.Id)!;
                for (var py = 0; py < 4; py++)
                for (var px = 0; px < 4; px++)
                    if (sp[py][px] >= 0) Px(sx + px, sy + py, sp[py][px]);
            }
        }
        foreach (var m in s.Motes) Px(m.X - cx, Top + m.Y - cy, m.Life < m.Max * 0.3f ? Mix(m.Color, 0, 0.45f) : m.Color);
        foreach (var r in s.Rings)
            for (var a = 0; a < 24; a++)
            {
                var an = a * MathF.PI / 12;
                Px(r.X - cx + MathF.Cos(an) * r.R, Top + r.Y - cy + MathF.Sin(an) * r.R, a % 2 == 1 ? r.Color : 0xffffff);
            }
        // Blast flashes stop at a third of white, to keep the power draw down.
        if (s.Flash > 0)
        {
            var t = Math.Min(0.33f, s.Flash * 0.07f);
            for (var i = Top * vw; i < buf.Length; i++) buf[i] = Mix(buf[i], 0xffffff, t);
        }
        DrawHud(s, vw);
        DrawBanners(s, vw);
    }

    // ---------- HUD and banners ----------

    private sealed class BufDisplay : IDisplay
    {
        private readonly LoosestoneGame game;
        public BufDisplay(LoosestoneGame game) => this.game = game;
        public int Width => game.vwNow;
        public int Height => 64;
        public void Clear() { }
        public void Update(int? frameIntervalMs) { }
        public void SetPixel(int x, int y, Color color) => game.Hud(x, y, (color.R << 16) | (color.G << 8) | color.B);
        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
        public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }
    }

    private BufDisplay? text;
    private static Color C(int rgb) => Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

    private void Text(int x, int y, string s, int color) => TinyFont.Draw(text ??= new BufDisplay(this), x, y, C(color), s);
    private void TextC(int y, string s, int color) => TinyFont.DrawCentered(text ??= new BufDisplay(this), vwNow / 2, y, C(color), s);

    private void Strip(int y, string s, int color)
    {
        for (var yy = y - 2; yy < y + 7; yy++)
        for (var x = 0; x < vwNow; x++)
            Hud(x, yy, HudBack);
        TextC(y, s, color);
    }

    private void Panel(int y0, int y1)
    {
        for (var y = y0; y < y1; y++)
        for (var x = 0; x < vwNow; x++)
            Hud(x, y, y == y0 || y == y1 - 1 ? 0x6b4226 : HudBack);
    }

    private void DrawHud(Seat s, int vw)
    {
        var cave = s.Cave;
        for (var y = 0; y < Top; y++)
        for (var x = 0; x < vw; x++)
            buf[y * vw + x] = y == Top - 1 ? HudLine : HudBack;
        var gemColor = cave.Open ? (tick % 20 < 10 ? GemMid : 0xffffff) : s.HudFlash > 0 ? GemMid : 0xffffff;
        var time = ((int)Math.Ceiling(cave.TimeLeft)).ToString();
        var low = cave.TimeLeft <= 10 && s.Phase == Phase.Play;
        var timeColor = low ? (tick % 20 < 10 ? 0xff4a3a : 0x7a2a20) : 0xffffff;
        if (vw == 64)
        {
            var gem = new[] { "00l00", "0lgg0", "lggdd", "0gdd0", "00d00" };
            for (var y = 0; y < 5; y++)
            for (var x = 0; x < 5; x++)
                if (gem[y][x] != '0') Hud(1 + x, 1 + y, gem[y][x] == 'l' ? GemLight : gem[y][x] == 'g' ? GemMid : GemDark);
            Text(8, 1, $"{cave.Gems}/{cave.Spec.Quota}", gemColor);
            for (var x = 30; x < 33; x++)
            {
                Hud(x, 1, Timber);
                Hud(x, 5, Timber);
            }
            for (var y = 2; y < 5; y++) Hud(31, y, Post);
            Text(34, 1, cave.Props.ToString(), cave.Props > 0 ? 0xffffff : 0x6b5a4c);
            Hud(41, 1, Lamp);
            for (var y = 2; y < 6; y++) Hud(40, y, Fuse);
            Text(43, 1, cave.Charges.ToString(), cave.Charges > 0 ? 0xffffff : 0x6b5a4c);
            Text(64 - time.Length * 4, 1, time, timeColor);
        }
        else
        {
            Text(1, 1, $"{cave.Gems}/{cave.Spec.Quota}", gemColor);
            Text(32 - time.Length * 4, 1, time, timeColor);
            for (var w = 0; w < 2; w++)
                Hud(1 + w * 3, 6, w < s.Wins ? Lamp : 0x3a2a1a);
        }
        // Holding Green still to give up: a bar fills along the HUD's bottom edge.
        if (s.GreenStill > GiveUpWarn && s.Phase == Phase.Play)
        {
            var n = (s.GreenStill - GiveUpWarn) * vw / (GiveUpTicks - GiveUpWarn);
            for (var x = 0; x < Math.Min(vw, n); x++) Hud(x, Top - 1, Warn);
        }
    }

    private void DrawBanners(Seat s, int vw)
    {
        var cave = s.Cave;
        var wide = vw == 64;
        if (s.Banner > 0 && s.Phase == Phase.Play)
            Strip(Top + 3, s.BannerText, s.Banner < 15 && tick % 4 < 2 ? GemDark : s.BannerText == "ROCKFALL" ? Warn : GemMid);
        if (s.GreenStill > GiveUpWarn && s.Phase == Phase.Play) Strip(30, "GIVE UP?", Warn);
        switch (s.Phase)
        {
            case Phase.Intro when s.Pt < (Race ? RaceIntroTicks : IntroTicks) - 28:
                Panel(14, 52);
                if (wide)
                {
                    TextC(18, "CAVE " + (s.CaveNo + 1), 0xffffff);
                    TextC(26, cave.Spec.Name, Helmet);
                    TextC(34, $"NEED {cave.Spec.Quota} GEMS", GemMid);
                    TextC(42, "LIVES " + s.Lives, 0xd2b99c);
                }
                else
                {
                    TextC(18, "ROUND " + Round, 0xffffff);
                    TextC(26, cave.Spec.Short, Helmet);
                    TextC(34, "NEED " + cave.Spec.Quota, GemMid);
                    TextC(42, s.Id == 0 ? "P1" : "P2", s.Id == 0 ? Suit1 : Suit2);
                }
                break;
            case Phase.Dead when s.Pt > 20:
                Strip(30, wide || cave.Why.Length * 4 <= vw + 1 ? cave.Why : cave.Why.Split(' ')[0], Warn);
                break;
            case Phase.Win:
                Panel(16, 50);
                TextC(20, "CAVE CLEAR", Helmet);
                TextC(29, "TIME " + (int)Math.Ceiling(cave.TimeLeft), 0xffffff);
                TextC(38, "SCORE " + s.Score, GemMid);
                break;
            case Phase.RoundEnd:
                Panel(16, 50);
                var won = roundWinner == s.Id;
                TextC(20, won ? "YOU WIN" : "TOO SLOW", won ? Helmet : Warn);
                TextC(30, "ROUND", 0xffffff);
                TextC(38, $"{s.Wins} - {seats[1 - s.Id].Wins}", GemMid);
                break;
            case Phase.Over:
                Panel(10, 58);
                if (Race)
                {
                    var champ = s.Wins >= 2;
                    TextC(16, champ ? "WINNER" : "BEATEN", champ ? (tick % 20 < 12 ? Helmet : 0xffffff) : Warn);
                    TextC(28, $"{s.Wins} - {seats[1 - s.Id].Wins}", GemMid);
                }
                else
                {
                    TextC(16, "GAME OVER", Warn);
                    TextC(26, "SCORE " + s.Score, 0xffffff);
                    TextC(36, "CAVE " + (s.CaveNo + 1), GemMid);
                }
                break;
        }
    }
}
