using System.Drawing;
using Core;
using Core.Display;
using Core.Fonts;
using Threadlight.Bits;

namespace Threadlight;

// Effects and drawing. Each board draws into its own window: the whole 64x64 screen in 1P and Hunt, or a 32x64
// half in the race (player 2's half turned round to face them). The top 6 rows of a window are its HUD; under them
// the maze scrolls by. Light comes from the lamp and spreads only along open halls, never through a wall; walls
// you've seen stay faintly lit, so the dark slowly becomes a map.
public partial class ThreadlightGame
{
    public const int Top = 6, ViewH = 64 - Top;

    /// <summary>A pixel of spark or fray, in maze pixels.</summary>
    private sealed class Mote
    {
        public Mote(float x, float y, float vx, float vy, int color, int life, float gravity)
        {
            X = x; Y = y; Vx = vx; Vy = vy; Color = color; Life = Max = life; Gravity = gravity;
        }
        public float X, Y, Vx, Vy, Gravity;
        public int Color, Life, Max;
    }

    /// <summary>An expanding ring, in maze pixels.</summary>
    private sealed class Spread
    {
        public Spread(float x, float y, float max, int color) { X = x; Y = y; MaxR = max; Color = color; }
        public float X, Y, R = 1, MaxR;
        public int Color;
    }

    private static readonly int[] Stone = { 0xd8a868, 0x5cc0ae, 0xd0644a, 0x9a9ef0 };
    private const int Floor = 0x3a2a1c, ThreadCol = 0xff4a36, Bead = 0xffd0a0, Ember = 0xffae34, EmberHot = 0xfff0b0;
    private const int Lamp = 0xffe6a8, LampEdge = 0xffb050, GateCol = 0x52f0ff, GateShut = 0x3a9ab0;
    private const int Eye = 0xff2a14, EyeHot = 0xff8a30, Body = 0x9a2418, FlareCol = 0xfff0c8;
    private const int HudBack = 0x050a09, Mute = 0xa9c1bb, Warn = 0xff5a48;

    private readonly Random fx = new();
    private int[] buf = new int[64 * 64];
    private int vwNow, ox, oy;

    private float Rand(float min, float max) => min + (float)fx.NextDouble() * (max - min);

    private static (int X, int Y) Centre(Labyrinth l, int c) => (l.X(c) * 4 + 2, l.Y(c) * 4 + 2);

    private static int Sc(int c, float k)
    {
        k = Math.Clamp(k, 0, 1);
        return ((int)(((c >> 16) & 255) * k) << 16) | ((int)(((c >> 8) & 255) * k) << 8) | (int)((c & 255) * k);
    }

    private static int Add(int a, int b) =>
        (Math.Min(255, ((a >> 16) & 255) + ((b >> 16) & 255)) << 16) | (Math.Min(255, ((a >> 8) & 255) + ((b >> 8) & 255)) << 8) | Math.Min(255, (a & 255) + (b & 255));

    private static int Max(int a, int b) =>
        (Math.Max((a >> 16) & 255, (b >> 16) & 255) << 16) | (Math.Max((a >> 8) & 255, (b >> 8) & 255) << 8) | Math.Max(a & 255, b & 255);

    private int Vw => Race ? 32 : 64;

    // ---------- Effects ----------

    private static void UpdateEffects(Board b)
    {
        foreach (var m in b.Motes)
        {
            m.Vx *= 0.93f;
            m.Vy = m.Vy * 0.93f + m.Gravity;
            m.X += m.Vx;
            m.Y += m.Vy;
            m.Life--;
        }
        b.Motes.RemoveAll(m => m.Life <= 0);
        foreach (var r in b.Rings) r.R += 0.6f;
        b.Rings.RemoveAll(r => r.R > r.MaxR);
        if (b.Shake > 0) b.Shake--;
        if (b.Flash > 0) b.Flash--;
        if (b.Banner > 0) b.Banner--;
        if (b.HudFlash > 0) b.HudFlash--;
    }

    private void Sparks(Board b, float x, float y, int color, int n, float speed)
    {
        for (var i = 0; i < n; i++)
        {
            var a = Rand(0, MathF.Tau);
            var v = speed * Rand(0.3f, 1.3f);
            b.Motes.Add(new(x, y, MathF.Cos(a) * v, MathF.Sin(a) * v, i % 3 == 0 ? 0xffffff : color, 18 + (int)Rand(0, 24), 0));
        }
    }

    private void FollowCamera(Board b, bool snap)
    {
        var lab = b.Lab;
        int vw = Vw, ww = lab.W * 4 + 1, wh = lab.H * 4 + 1;
        var tx = ww <= vw ? -(vw - ww) / 2 : Math.Clamp(b.Me.X - vw / 2f, 0, ww - vw);
        var ty = wh <= ViewH ? -(ViewH - wh) / 2 : Math.Clamp(b.Me.Y - ViewH / 2f, 0, wh - ViewH);
        if (snap)
        {
            b.CamX = tx;
            b.CamY = ty;
            return;
        }
        b.CamX += (tx - b.CamX) * 0.18f;
        b.CamY += (ty - b.CamY) * 0.18f;
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay screen)
    {
        if (!Race)
        {
            Render(boards[0], 64);
            Blit(screen, 64, false);
            return;
        }
        Render(boards[0], 32);
        Blit(screen, 32, false);
        Render(boards[1], 32);
        Blit(screen, 32, true);
    }

    private void Blit(IDisplay screen, int vw, bool turned)
    {
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < vw; x++)
        {
            var c = buf[y * vw + x];
            var color = Color.FromArgb((c >> 16) & 255, (c >> 8) & 255, c & 255);
            if (turned) screen.SetPixel(63 - x, 63 - y, color);
            else screen.SetPixel(x, y, color);
        }
    }

    /// <summary>Draws at a maze pixel, if it's inside the window under the HUD.</summary>
    private void Put(int wx, int wy, int c)
    {
        int sx = wx - ox, sy = wy - oy + Top;
        if (sx < 0 || sx >= vwNow || sy < Top || sy > 63) return;
        buf[sy * vwNow + sx] = c;
    }

    private void PutMax(int wx, int wy, int c)
    {
        int sx = wx - ox, sy = wy - oy + Top;
        if (sx < 0 || sx >= vwNow || sy < Top || sy > 63) return;
        buf[sy * vwNow + sx] = Max(buf[sy * vwNow + sx], c);
    }

    private void PutAdd(int wx, int wy, int c)
    {
        int sx = wx - ox, sy = wy - oy + Top;
        if (sx < 0 || sx >= vwNow || sy < Top || sy > 63) return;
        buf[sy * vwNow + sx] = Add(buf[sy * vwNow + sx], c);
    }

    private float LampRadius(Board b)
    {
        var frac = b.OilMax > 0 ? b.Oil / b.OilMax : 0;
        // Full reach until the oil is half gone, then the light pulls in round you.
        return 1.4f + 2.8f * Math.Min(1, frac / 0.5f) + MathF.Sin(tick * 0.21f) * 0.07f + MathF.Sin(tick * 0.53f) * 0.05f;
    }

    private void Render(Board b, int vw)
    {
        if (buf.Length != vw * 64) buf = new int[vw * 64];
        vwNow = vw;
        Array.Fill(buf, 0);
        var lab = b.Lab;
        int n = lab.W, m = lab.H, N = lab.N;
        var sh = b.Shake > 0 ? (int)Math.Min(2, b.Shake / 4f) : 0;
        ox = (int)MathF.Round(b.CamX) + (sh > 0 ? fx.Next(-sh, sh + 1) : 0);
        oy = (int)MathF.Round(b.CamY) + (sh > 0 ? fx.Next(-sh, sh + 1) : 0);
        var stone = Stone[lab.Spec.Ring];
        var lit = b.Phase != Phase.Hit || b.Why != "LAMP OUT";
        var R = lit ? LampRadius(b) : 0.6f;
        var amb = lab.Spec.Lit ? 0.78f : b.Glare > 0 ? 0.6f * b.Glare / GlareTicks : 0;

        // Light per cell, by steps along open halls from the lamp; glows from embers, the gate and flares.
        lab.Distances(b.Me.Cell(lab), (int)MathF.Ceiling(R) + 2, b.Dist);
        for (var c = 0; c < N; c++)
        {
            b.Light[c] = b.Dist[c] >= 0 ? Math.Clamp(1.3f - b.Dist[c] / (R + 0.6f), 0, 1) : 0;
            if (b.Light[c] > 0.3f) lab.Seen[c] = true;
            b.Glow[c] = 0;
        }
        for (var c = 0; c < N; c++)
            if (lab.Ember[c]) Glow(b, c, Ember, 0.45f + 0.12f * MathF.Sin(tick * 0.2f + c), 0.45f);
        var open = b.Got >= lab.EmberCount;
        if (open) Glow(b, lab.Gate, GateCol, 0.55f + 0.25f * MathF.Sin(tick * 0.15f), 0.5f);
        if (b.FlareDist != null)
            for (var c = 0; c < N; c++)
            {
                if (b.FlareDist[c] < 0) continue;
                var k = 1 - Math.Abs(b.FlareDist[c] - b.FlareFront) / 1.6f;
                if (k > 0) b.Glow[c] = Add(b.Glow[c], Sc(FlareCol, k * 0.33f));
            }

        var rad = R * 4 + 3;
        Span<int> cs = stackalloc int[4];
        for (var sy = 0; sy < ViewH; sy++)
        for (var sx = 0; sx < vw; sx++)
        {
            int wx = ox + sx, wy = oy + sy;
            if (wx < 0 || wy < 0 || wx > 4 * n || wy > 4 * m) continue;
            int ix = wx >> 2, iy = wy >> 2, rx = wx & 3, ry = wy & 3, count = 0;
            var wall = true;
            if (rx != 0 && ry != 0)
            {
                cs[count++] = iy * n + ix;
                wall = false;
            }
            else if (ry != 0)
            {
                // A wall line between columns ix-1 and ix.
                if (ix > 0) cs[count++] = iy * n + ix - 1;
                if (ix < n) cs[count++] = iy * n + ix;
                wall = !(ix > 0 && ix < n && lab.Opens(iy * n + ix, 3));
            }
            else if (rx != 0)
            {
                if (iy > 0) cs[count++] = (iy - 1) * n + ix;
                if (iy < m) cs[count++] = iy * n + ix;
                wall = !(iy > 0 && iy < m && lab.Opens(iy * n + ix, 0));
            }
            else
            {
                for (var dy = -1; dy <= 0; dy++)
                for (var dx = -1; dx <= 0; dx++)
                {
                    int x = ix + dx, y = iy + dy;
                    if (x >= 0 && y >= 0 && x < n && y < m) cs[count++] = y * n + x;
                }
            }
            float pl = 0;
            bool seen = false;
            var g = 0;
            for (var i = 0; i < count; i++)
            {
                pl = Math.Max(pl, b.Light[cs[i]]);
                seen |= lab.Seen[cs[i]];
                g = Max(g, b.Glow[cs[i]]);
            }
            var dxp = wx - b.Me.X;
            var dyp = wy - b.Me.Y;
            var e = Math.Clamp(1.15f - MathF.Sqrt(dxp * dxp + dyp * dyp) / rad, 0, 1);
            var lp = Math.Max(amb, pl * e);
            var col = wall
                ? Add(Sc(stone, Math.Max(seen ? 0.15f : 0, lp > 0.03f ? 0.14f + 0.86f * lp : 0)), Sc(g, 0.8f))
                : Add(Sc(Floor, lp * 0.55f), Sc(g, 0.5f));
            buf[(sy + Top) * vw + sx] = col;
        }

        float LightAt(int x, int y)
        {
            var c = Math.Clamp(y >> 2, 0, m - 1) * n + Math.Clamp(x >> 2, 0, n - 1);
            var dx = x - b.Me.X;
            var dy = y - b.Me.Y;
            return Math.Max(amb, b.Light[c] * Math.Clamp(1.15f - MathF.Sqrt(dx * dx + dy * dy) / rad, 0, 1));
        }

        // A passage about to swap flickers: the one closing shows stone, the one opening blinks dark.
        if (b.Swap is { } s)
        {
            var on = tick % 8 < 4;
            foreach (var (x, y) in lab.SidePixels(s.C, s.D)) Put(x, y, Sc(stone, on ? 0.75f : 0.3f));
            foreach (var (x, y) in lab.SidePixels(s.A, s.K)) Put(x, y, on ? 0 : Sc(stone, 0.5f));
        }

        for (var c = 0; c < N; c++)
        {
            if (!lab.Ember[c]) continue;
            var (x, y) = Centre(lab, c);
            var tw = 0.75f + 0.25f * MathF.Sin(tick * 0.25f + c * 1.7f);
            Put(x, y, Sc(EmberHot, tw));
            for (var d = 0; d < 4; d++) PutMax(x + Labyrinth.DX[d], y + Labyrinth.DY[d], Sc(Ember, tw * 0.7f));
        }

        {
            var (x, y) = Centre(lab, lab.Gate);
            for (var i = 0; i < 8; i++)
            {
                var (dx, dy) = RingPx[i];
                if (open) Put(x + dx, y + dy, Sc(GateCol, ((i - (tick >> 2)) & 7) == 0 ? 1 : 0.4f));
                else Put(x + dx, y + dy, Sc(GateShut, Math.Max(lab.Seen[lab.Gate] ? 0.28f : 0, LightAt(x, y) * 0.7f)));
            }
            if (open) Put(x, y, Sc(0xffffff, 0.6f + 0.4f * MathF.Sin(tick * 0.2f)));
        }

        DrawThread(b);

        foreach (var mo in b.Motes)
            PutAdd((int)MathF.Round(mo.X), (int)MathF.Round(mo.Y), Sc(mo.Color, Math.Min(1, mo.Life / 20f)));
        foreach (var r in b.Rings)
            for (var a = 0; a < 24; a++)
            {
                var an = a * MathF.PI / 12;
                PutMax((int)MathF.Round(r.X + MathF.Cos(an) * r.R), (int)MathF.Round(r.Y + MathF.Sin(an) * r.R), a % 2 == 1 ? r.Color : 0xffffff);
            }

        if (b.W is { } w)
        {
            var k = LightAt(w.M.X, w.M.Y);
            if (k > 0.05f)
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                    Put(w.M.X + dx, w.M.Y + dy, Sc(Body, 0.35f + 0.65f * k));
            // The eyes show even in pitch black; they flare orange on your thread. Asleep they're shut,
            // except in Hunt, where the hunter needs to see where they are.
            var eye = w.Wake > 0 ? (Hunt ? Sc(Eye, 0.3f) : -1) : w.Scent ? (tick % 10 < 6 ? EyeHot : Eye) : Sc(Eye, 0.8f);
            if (eye >= 0)
            {
                Put(w.M.X - 1, w.M.Y - 1, eye);
                Put(w.M.X + 1, w.M.Y - 1, eye);
            }
        }

        if (!(b.Phase == Phase.Hit && b.Pt > 30) && b.Phase != Phase.Over)
            for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
                Put(b.Me.X + dx, b.Me.Y + dy, dx == 0 && dy == 0 ? 0xffffff : dx != 0 && dy != 0 ? Sc(LampEdge, 0.6f) : Lamp);

        // Flashes stop at a third of full brightness, to keep the power draw down.
        if (b.Flash > 0)
        {
            var t = Math.Min(0.33f, b.Flash * 0.033f);
            for (var i = Top * vw; i < buf.Length; i++) buf[i] = Add(buf[i], Sc(b.Why == "CAUGHT" ? 0xff3020 : 0xffffff, t));
        }
        DrawHud(b, vw);
        DrawBanners(b, vw);
    }

    private static readonly (int, int)[] RingPx = { (-1, -1), (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0) };

    private static void Glow(Board b, int c, int col, float k, float spread)
    {
        var lab = b.Lab;
        b.Glow[c] = Add(b.Glow[c], Sc(col, k));
        for (var d = 0; d < 4; d++)
            if (lab.Opens(c, d))
            {
                var nc = lab.Next(c, d);
                b.Glow[nc] = Add(b.Glow[nc], Sc(col, k * spread));
            }
    }

    /// <summary>The thread: a line through the hall centres from the entrance to you, with a bead of light running along it.</summary>
    private void DrawThread(Board b)
    {
        var lab = b.Lab;
        var th = b.Thread;
        if (th.Count == 0) return;
        var (lx, ly) = Centre(lab, th[^1]);
        var length = (th.Count - 1) * 4 + Math.Abs(b.Me.X - lx) + Math.Abs(b.Me.Y - ly);
        var head = tick * 1.4f % (length + 30);
        var i = 0;
        void Dot(int x, int y)
        {
            var k = Math.Max(0, 1 - Math.Abs(i - head) / 3);
            PutMax(x, y, Add(Sc(ThreadCol, 0.55f), Sc(Bead, k)));
            i++;
        }
        for (var j = 1; j < th.Count; j++)
        {
            var (ax, ay) = Centre(lab, th[j - 1]);
            var (bx, by) = Centre(lab, th[j]);
            for (var s = 0; s < 4; s++) Dot(ax + Math.Sign(bx - ax) * s, ay + Math.Sign(by - ay) * s);
        }
        int x0 = lx, y0 = ly;
        while (x0 != b.Me.X || y0 != b.Me.Y)
        {
            Dot(x0, y0);
            x0 += Math.Sign(b.Me.X - x0);
            y0 += Math.Sign(b.Me.Y - y0);
        }
    }

    // ---------- HUD and banners ----------

    private sealed class BufDisplay : IDisplay
    {
        private readonly ThreadlightGame game;
        public BufDisplay(ThreadlightGame game) => this.game = game;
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

    private void Hud(int x, int y, int c)
    {
        if (x >= 0 && x < vwNow && y >= 0 && y < 64) buf[y * vwNow + x] = c;
    }

    private void TextC(int y, string s, int color) => TinyFont.DrawCentered(text ??= new BufDisplay(this), vwNow / 2, y, C(color), s);

    private void Strip(int y, string s, int color)
    {
        for (var yy = y - 2; yy < y + 7; yy++)
        for (var x = 0; x < vwNow; x++)
            Hud(x, yy, HudBack);
        TextC(y, s, color);
    }

    private void Panel(int y0, int y1, int edge)
    {
        for (var y = y0; y < y1; y++)
        for (var x = 0; x < vwNow; x++)
            Hud(x, y, y == y0 || y == y1 - 1 ? Sc(edge, 0.5f) : HudBack);
    }

    private void DrawHud(Board b, int vw)
    {
        var lab = b.Lab;
        var stone = Stone[lab.Spec.Ring];
        for (var y = 0; y < Top; y++)
        for (var x = 0; x < vw; x++)
            buf[y * vw + x] = y == Top - 1 ? Sc(stone, 0.3f) : HudBack;
        // Ember pips.
        for (var i = 0; i < lab.EmberCount; i++)
        {
            var lit = i < b.Got;
            var c = lit ? (b.HudFlash > 0 && i == b.Got - 1 ? 0xffffff : Ember) : 0x4a3a22;
            for (var y = 1; y < 4; y++)
            for (var x = 0; x < 2; x++)
                Hud(1 + i * 3 + x, y, y == 1 && !lit ? 0x2e2416 : c);
        }
        // The oil bar.
        int x0 = vw == 64 ? 18 : 14, len = vw == 64 ? 24 : 14;
        var f = b.OilMax > 0 ? Math.Clamp(b.Oil / b.OilMax, 0, 1) : 0;
        var oil = f < 0.25f && tick % 20 < 10 && b.Phase == Phase.Play ? 0xff4020 : f < 0.5f ? 0xffa030 : Lamp;
        for (var i = 0; i < len; i++)
        {
            var on = i < f * len;
            Hud(x0 + i, 1, on ? oil : 0x2a2418);
            Hud(x0 + i, 2, on ? oil : 0x2a2418);
            Hud(x0 + i, 3, on ? Sc(oil, 0.55f) : 0x1a160f);
        }
        if (vw == 64)
        {
            for (var i = 0; i < Flares; i++) Hud(44 + i * 2, 2, i < b.FlaresLeft ? FlareCol : 0x2a2820);
            for (var i = 0; i < Snips; i++) Hud(49 + i * 2, 2, i < b.SnipsLeft ? 0x3d7bff : 0x16203a);
            if (Hunt)
            {
                // Who's running: P1 cream, P2 green, as a pip at the right.
                for (var y = 1; y < 4; y++)
                for (var x = 59; x < 63; x++)
                    Hud(x, y, runner == 0 ? Lamp : 0x2fc95a);
            }
            else
                for (var i = 0; i < Lives; i++)
                for (var y = 1; y < 4; y++)
                {
                    Hud(56 + i * 3, y, i < b.Lives ? ThreadCol : 0x3a1814);
                    Hud(57 + i * 3, y, i < b.Lives ? ThreadCol : 0x3a1814);
                }
        }
        else
            for (var w = 0; w < 2; w++)
            for (var y = 1; y < 4; y++)
                Hud(29 + w * 2, y, w < b.Wins ? Lamp : 0x3a2a1a);
    }

    private void DrawBanners(Board b, int vw)
    {
        var lab = b.Lab;
        var wide = vw == 64;
        var stone = Stone[lab.Spec.Ring];
        if (b.Banner > 0 && b.Phase == Phase.Play)
            Strip(Top + 4, b.BannerText, b.Banner < 15 && tick % 4 < 2 ? Sc(GateCol, 0.5f) : GateCol);
        switch (b.Phase)
        {
            case Phase.Intro when b.Pt < b.IntroLen - 20:
                if (b.IntroLen == RespawnTicks)
                {
                    Strip(29, Race ? "AGAIN" : Hunt ? "RUN" : "LIVES " + b.Lives, Lamp);
                    break;
                }
                Panel(14, 52, stone);
                if (Hunt)
                {
                    TextC(18, "ROUND " + Round, 0xffffff);
                    TextC(26, $"P{runner + 1} RUNS", runner == 0 ? Lamp : 0x2fc95a);
                    TextC(34, $"P{2 - runner} HUNTS", Warn);
                    TextC(42, "EMBERS " + lab.EmberCount, Ember);
                }
                else if (wide)
                {
                    TextC(18, "MAZE " + (b.MazeNo + 1), 0xffffff);
                    TextC(26, lab.Spec.Name, stone);
                    TextC(34, "EMBERS " + lab.EmberCount, Ember);
                    TextC(42, "LIVES " + b.Lives, Mute);
                }
                else
                {
                    TextC(18, "ROUND " + Round, 0xffffff);
                    TextC(26, b.Id == 0 ? "P1" : "P2", Lamp);
                    TextC(34, lab.EmberCount + " EMBERS", Ember);
                    TextC(42, $"{b.Wins} - {boards[1 - b.Id].Wins}", Mute);
                }
                break;
            case Phase.Hit when b.Pt > 20:
                Strip(29, b.Why, Warn);
                break;
            case Phase.Clear:
                Panel(16, 50, GateCol);
                TextC(20, "ESCAPED!", GateCol);
                TextC(29, "OIL " + (int)Math.Ceiling(b.Oil / TicksPerSecond), Lamp);
                TextC(38, "SCORE " + b.Score, 0xffffff);
                break;
            case Phase.RoundEnd when Race:
                Panel(16, 50, stone);
                var won = roundWinner == b.Id;
                TextC(20, won ? "YOU WIN" : "TOO SLOW", won ? GateCol : Warn);
                TextC(30, "ROUND", 0xffffff);
                TextC(38, $"{b.Wins} - {boards[1 - b.Id].Wins}", Lamp);
                break;
            case Phase.RoundEnd:
                Panel(12, 54, stone);
                TextC(16, b.Escaped ? "ESCAPED!" : b.Why, b.Escaped ? GateCol : Warn);
                TextC(25, $"P{runner + 1} +{lastRun}", runner == 0 ? Lamp : 0x2fc95a);
                TextC(35, "P1 " + huntScore[0], Lamp);
                TextC(43, "P2 " + huntScore[1], 0x2fc95a);
                break;
            case Phase.Over:
                Panel(10, 56, Warn);
                if (Race)
                {
                    var champ = b.Wins >= 2;
                    TextC(16, champ ? "WINNER" : "BEATEN", champ ? (tick % 20 < 12 ? GateCol : 0xffffff) : Warn);
                    TextC(28, $"{b.Wins} - {boards[1 - b.Id].Wins}", Lamp);
                }
                else if (Hunt)
                {
                    var res = Outcome();
                    TextC(16, res == GameOverState.Draw ? "DRAW" : res == GameOverState.Player1Wins ? "P1 WINS" : "P2 WINS", tick % 20 < 12 ? GateCol : 0xffffff);
                    TextC(28, "P1 " + huntScore[0], Lamp);
                    TextC(37, "P2 " + huntScore[1], 0x2fc95a);
                }
                else
                {
                    TextC(16, "GAME OVER", Warn);
                    TextC(26, "SCORE " + b.Score, 0xffffff);
                    TextC(36, "MAZE " + (b.MazeNo + 1), stone);
                }
                break;
        }
    }
}
