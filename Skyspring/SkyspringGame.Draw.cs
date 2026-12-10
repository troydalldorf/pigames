using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Skyspring.Bits;

namespace Skyspring;

public partial class SkyspringGame
{
    private static readonly Color PipBody = Color.FromArgb(255, 122, 162);
    private static readonly Color PipDark = Color.FromArgb(217, 79, 124);
    private static readonly Color PipLight = Color.FromArgb(255, 176, 200);
    private static readonly Color Eye = Color.FromArgb(26, 16, 48);
    private static readonly Color Coil = Color.FromArgb(201, 209, 220);
    private static readonly Color SpringRed = Color.FromArgb(255, 77, 94);
    private static readonly Color Yellow = Color.FromArgb(255, 210, 63);
    private static readonly Color Flame = Color.FromArgb(255, 106, 42);
    private static readonly Color Cyan = Color.FromArgb(111, 227, 255);
    private static readonly Color StarLight = Color.FromArgb(255, 246, 160);
    private static readonly Color Puff = Color.FromArgb(230, 236, 245);
    private static readonly Color Feather = Color.FromArgb(255, 224, 234);
    private static readonly Color Cream = Color.FromArgb(255, 244, 220);
    private static readonly Color CloudShade = Color.FromArgb(226, 196, 143);
    private static readonly Color CrowBody = Color.FromArgb(43, 34, 56);
    private static readonly Color CrowWing = Color.FromArgb(74, 61, 94);
    private static readonly Color Beak = Color.FromArgb(255, 176, 32);
    private static readonly Color FogColor = Color.FromArgb(110, 60, 150);
    private static readonly Color FogLight = Color.FromArgb(200, 150, 255);
    private static readonly Color HudInk = Color.FromArgb(16, 24, 40);
    private static readonly Color PipEmpty = Color.FromArgb(43, 51, 80);

    /// <summary>The sky by height in metres: dawn on the rooftops, day in the clouds, storm, then night.
    /// Kept fairly dim: the whole screen is sky, and bright full frames sag the box's supply.</summary>
    private static readonly (float Metres, Color Color)[] Sky =
    {
        (0, Color.FromArgb(120, 72, 58)), (40, Color.FromArgb(44, 96, 138)), (120, Color.FromArgb(28, 86, 140)),
        (200, Color.FromArgb(22, 70, 128)), (250, Color.FromArgb(48, 48, 90)), (330, Color.FromArgb(36, 30, 72)),
        (400, Color.FromArgb(18, 14, 42)), (480, Color.FromArgb(5, 4, 16)),
    };

    public void Draw(IDisplay display)
    {
        foreach (var c in climbers) DrawClimber(display, c);
    }

    private static Color SkyAt(float metres)
    {
        for (var i = 1; i < Sky.Length; i++)
            if (metres < Sky[i].Metres)
                return Mix(Sky[i - 1].Color, Sky[i].Color, Math.Clamp((metres - Sky[i - 1].Metres) / (Sky[i].Metres - Sky[i - 1].Metres), 0, 1));
        return Sky[^1].Color;
    }

    private static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    private static uint Hash(int a, int b)
    {
        var h = (uint)(a * 73856093 ^ b * 19349663);
        h = (h ^ (h >> 13)) * 1274126177u;
        return h;
    }

    private void DrawClimber(IDisplay display, Climber c)
    {
        var t = c.Tower;
        var w = t.Width;
        var cam = (int)MathF.Round(t.Cam);
        var amplitude = c.Shake > 6 ? 2 : 1;
        var view = new TowerView(display, c.Id, Duel) { OffsetX = c.Shake > 0 ? random.Next(-amplitude, amplitude + 1) : 0 };
        var still = new TowerView(display, c.Id, Duel);

        // Sky, with drifting clouds low down and stars high up.
        for (var y = 0; y < 64; y++)
        {
            var wy = cam + y;
            var metres = Tower.MetresAt(wy);
            var sky = SkyAt(metres);
            for (var x = 0; x < w; x++)
            {
                var color = sky;
                if (metres > 330)
                {
                    var sy = (int)MathF.Floor(y + t.Cam * 0.3f);
                    var h = Hash(x + c.Id * 7, sy);
                    if (h % 89 == 0)
                    {
                        var twinkle = (tick + (int)(h >> 8) % 40) % 40 < 34 ? 0.85f : 0.3f;
                        color = Mix(color, Color.White, Math.Clamp((metres - 330) / 80, 0, 1) * twinkle);
                    }
                }
                if (metres is > 50 and < 340)
                {
                    var ly = y + t.Cam * 0.5f;
                    var band = (int)MathF.Floor(ly / 20);
                    var cx = (int)(Hash(band, 7) % (uint)(w + 6));
                    var dx = Math.Min(Math.Abs(x - cx), Math.Min(Math.Abs(x - cx + w + 6), Math.Abs(x - cx - w - 6)));
                    var cy = band * 20 + 10;
                    if (dx * dx / 64f + (ly - cy) * (ly - cy) / 5.8f < 1)
                        color = Mix(color, Color.White, 0.2f * Math.Clamp(Math.Min(metres - 50, 340 - metres) / 30, 0, 1));
                }
                if (Duel && x == w - 1) color = ColorFx.Dim(color, 0.45f);
                still.SetPixel(x, y, color);
            }
        }
        if (c.Flash > 0)
        {
            var f = ColorFx.Dim(c.FlashColor, 0.06f * c.Flash);
            for (var y = 0; y < 64; y++)
            for (var x = 0; x < w; x++)
                still.SetPixel(x, y, f);
        }
        if (c.Bolt > 0)
        {
            var x = c.BoltX;
            for (var y = 0; y < 40; y++)
            {
                x += (int)(Hash(y, c.BoltX + tick / 7) % 3) - 1;
                still.SetPixel(Math.Clamp(x, 0, w - 1), y, Color.White);
                still.SetPixel(Math.Clamp(x + 1, 0, w - 1), y, Color.FromArgb(200, 192, 255));
            }
        }

        // The town below, sinking away slower than the ledges.
        foreach (var (bx, bw, top) in c.Buildings)
        {
            var sy = (int)MathF.Round(top - t.Cam * 0.45f);
            for (var y = Math.Max(0, sy); y < 64; y++)
            for (var x = bx; x < bx + bw; x++)
            {
                if (x < 0 || x >= w) continue;
                var ry = y - sy;
                var window = ry > 1 && (x - bx) % 3 == 1 && ry % 3 == 1;
                var color = window ? (Hash(x, ry) % 3 != 0 ? Color.FromArgb(170, 130, 70) : Color.FromArgb(70, 44, 56))
                    : ry == 0 ? Color.FromArgb(110, 66, 82) : Color.FromArgb(78, 44, 62);
                view.SetPixel(x, y, color);
            }
        }

        foreach (var l in t.Ledges) DrawLedge(view, c, l, cam);

        foreach (var s in t.Stars)
        {
            var y = (int)MathF.Round(s.Y) - cam + (int)MathF.Round(MathF.Sin(tick * 0.1f + s.X) * 0.6f);
            var x = (int)MathF.Round(s.X);
            var twinkle = (tick >> 3) % 4 == 0;
            Put(view, x + 1, y, w, Yellow);
            Put(view, x, y + 1, w, Yellow);
            Put(view, x + 1, y + 1, w, twinkle ? Color.White : StarLight);
            Put(view, x + 2, y + 1, w, Yellow);
            Put(view, x + 1, y + 2, w, Yellow);
        }

        foreach (var crow in t.CrowList)
        {
            var x = (int)MathF.Round(crow.X);
            var y = (int)MathF.Round(crow.Y) - cam;
            var right = crow.Vx > 0;
            var up = (tick >> 3) % 2 == 0;
            var body = crow.Dead ? CrowWing : CrowBody;
            for (var i = 0; i < 4; i++) Put(view, x + i, y + 1, w, body);
            Put(view, x + (right ? 4 : -1), y + 1, w, Beak);
            Put(view, x + (right ? 3 : 0), y, w, body);
            Put(view, x + (right ? 3 : 0), y + 1, w, crow.Dead ? body : Color.White);
            Put(view, x + 1, y + (up ? 0 : 2), w, CrowWing);
            Put(view, x + 2, y + (up ? 0 : 2), w, CrowWing);
        }

        foreach (var p in t.Pebbles)
        {
            Put(view, (int)MathF.Round(p.X), (int)MathF.Round(p.Y) - cam, w, Color.White);
            Put(view, (int)MathF.Round(p.X), (int)MathF.Round(p.Y) - cam + 1, w, Yellow);
        }

        if (t.Fog)
        {
            var fogTop = t.FogY - cam;
            for (var x = 0; x < w; x++)
            {
                var top = (int)MathF.Round(fogTop + MathF.Sin(x * 0.5f + tick * 0.08f) * 1.2f);
                for (var y = Math.Max(0, top); y < 64; y++)
                {
                    var depth = y - top;
                    var color = depth == 0 ? FogLight : ColorFx.Dim(FogColor, Math.Max(0.35f, 0.8f - depth * 0.04f));
                    still.SetPixel(x, y, color);
                }
            }
        }

        DrawPip(view, c, cam);
        c.Fx.Draw(view, cam, w, tick);
        DrawHud(still, c);
    }

    private void DrawLedge(IDisplay view, Climber c, Ledge l, int cam)
    {
        var w = c.Tower.Width;
        var y = (int)MathF.Round(l.Y) - cam;
        if (y < -3 || y > 63) return;
        if (l.Kind == LedgeKind.Ground)
        {
            for (var yy = Math.Max(0, y); yy < 64; yy++)
            for (var x = 0; x < w; x++)
                view.SetPixel(x, yy, yy == y ? Color.FromArgb(110, 200, 96) : yy == y + 1 ? Color.FromArgb(54, 138, 60)
                    : Hash(x, yy) % 5 != 0 ? Color.FromArgb(84, 58, 46) : Color.FromArgb(102, 72, 58));
            return;
        }
        var x0 = (int)MathF.Round(l.X);
        var split = l.Falling ? (int)MathF.Round(l.FallV * 3) : 0;
        var warned = l.Sabotaged && c.Warn > 0 && tick % 8 < 4;
        for (var i = 0; i < l.W; i++)
        {
            var x = x0 + i + (l.Falling ? (i < l.W / 2 ? -split : split) : 0);
            Color top;
            Color? under;
            switch (l.Kind)
            {
                case LedgeKind.Solid:
                    top = Color.FromArgb(126, 227, 109);
                    under = i == 0 || i == l.W - 1 ? Color.FromArgb(47, 122, 54) : Color.FromArgb(62, 158, 69);
                    break;
                case LedgeKind.Slider:
                    top = Color.FromArgb(159, 220, 255);
                    under = (i == 0 || i == l.W - 1) && tick % 20 < 10 ? Color.White : Color.FromArgb(58, 120, 201);
                    break;
                default:
                    top = (i + x0) % 3 == 0 ? Color.FromArgb(233, 214, 174) : Cream;
                    under = i % 2 == 1 ? CloudShade : null;
                    if (warned) top = PipLight;
                    break;
            }
            Put(view, x, y, w, top);
            if (under != null) Put(view, x, y + 1, w, under.Value);
        }
        if (!l.Spring) return;
        var sx = x0 + l.W / 2 - 1;
        if (l.Squash > 0)
            for (var i = 0; i < 3; i++) Put(view, sx + i, y - 1, w, SpringRed);
        else
        {
            for (var i = 0; i < 3; i++) Put(view, sx + i, y - 2, w, SpringRed);
            Put(view, sx, y - 1, w, Coil);
            Put(view, sx + 2, y - 1, w, Coil);
        }
    }

    private void DrawPip(IDisplay view, Climber c, int cam)
    {
        var t = c.Tower;
        if (t.State == PipState.Gone) return;
        var x = (int)MathF.Round(t.PipX);
        var y = (int)MathF.Round(t.PipY) - cam;
        var n = Color.Empty;
        Color[][] rows;
        if (t.State == PipState.Tumbling)
            rows = new[] { new[] { n, Coil, Coil, n }, new[] { n, PipDark, PipDark, n }, new[] { PipDark, PipBody, PipBody, PipBody }, new[] { PipBody, PipBody, Coil, Coil }, new[] { n, PipBody, PipBody, n } };
        else if (c.Squash > 0)
            rows = new[] { new[] { n, n, n, n }, new[] { n, PipBody, PipBody, n }, new[] { PipBody, PipBody, Color.White, Eye }, new[] { PipDark, PipDark, PipDark, PipDark }, new[] { Coil, Coil, Coil, Coil } };
        else
            rows = new[] { new[] { n, PipBody, PipBody, n }, new[] { PipBody, PipBody, Color.White, Eye }, new[] { PipDark, PipBody, PipBody, PipBody }, new[] { n, PipDark, PipDark, n }, new[] { n, Coil, Coil, n } };
        for (var r = 0; r < 5; r++)
        for (var k = 0; k < 4; k++)
        {
            var color = rows[r][t.Face > 0 ? k : 3 - k];
            if (color != n) Put(view, x + k, y + r, t.Width, color);
        }
        if (t.Rocket > 0 && tick % 4 < 2)
        {
            Put(view, x + 1, y + 5, t.Width, Yellow);
            Put(view, x + 2, y + 5, t.Width, Flame);
        }
    }

    private void DrawHud(IDisplay hud, Climber c)
    {
        var t = c.Tower;
        var w = t.Width;
        Outlined(hud, 1, 1, t.Height + "M", Color.White);

        var bar = Duel ? 8 : 16;
        var bx = w - bar - 1;
        var filled = (int)MathF.Round(t.Fuel / 100f * bar);
        var ready = t.Fuel >= Tower.RocketCost;
        for (var i = 0; i < bar; i++)
        {
            hud.SetPixel(bx + i, 1, HudInk);
            hud.SetPixel(bx + i, 4, HudInk);
            var color = i < filled ? (ready ? (tick % 30 < 20 ? Cyan : Color.FromArgb(58, 184, 216)) : Yellow) : PipEmpty;
            hud.SetPixel(bx + i, 2, color);
            hud.SetPixel(bx + i, 3, color);
        }
        hud.SetPixel(bx + bar / 2 - 1, 1, Color.White);
        hud.SetPixel(bx + bar / 2 - 1, 4, Color.White);
        if (Duel)
            for (var i = 0; i < 2; i++)
            {
                var color = i < wins[c.Id] ? Yellow : PipEmpty;
                hud.DrawRectangle(bx + i * 4, 6, 3, 2, color, color);
            }

        var blink = tick % 20 < 12;
        if (introLeft > 0)
        {
            var text = introLeft > 25
                ? Duel && (wins[0] > 0 || wins[1] > 0) ? wins[0] == 1 && wins[1] == 1 ? "DECIDER" : "ROUND " + (wins[0] + wins[1] + 1) : "READY"
                : "GO!";
            Band(hud, w, 26, text, introLeft > 25 ? Color.White : Yellow);
        }
        else if (c.Banner > 0 && t.Flying) Band(hud, w, 12, c.BannerText, c.Banner < 15 && tick % 4 < 2 ? Color.FromArgb(138, 160, 184) : Color.White);
        if (c.Warn > 0 && t.Flying && blink) TinyFont.DrawCentered(hud, w / 2, 9, PipLight, "CLOUDS");

        if (!Duel && t.State == PipState.Gone)
        {
            Band(hud, w, 18, "FELL", blink ? PipBody : Color.White);
            if (c.GoneTicks > 40)
            {
                Band(hud, w, 30, t.Height + " M", Color.White);
                Band(hud, w, 41, t.StarsTaken + " STARS", Yellow);
            }
        }
        if (Duel && roundOverAt >= 0 && tick - roundOverAt > 30)
        {
            var champion = wins.Max() >= 2;
            var won = roundWinner == c.Id;
            var text = roundWinner < 0 ? "DRAW" : won ? (champion ? "CHAMPION" : "ROUND WON") : champion ? "BEATEN" : "ROUND LOST";
            Band(hud, w, 26, text, roundWinner < 0 ? Color.White : won ? Yellow : PipBody);
            Band(hud, w, 44, t.Height + "M", Color.White);
        }
    }

    private static void Outlined(IDisplay hud, int x, int y, string text, Color color)
    {
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) TinyFont.Draw(hud, x + dx, y + dy, HudInk, text);
        TinyFont.Draw(hud, x, y, color, text);
    }

    /// <summary>A dark band with centred text; words go on separate lines when it won't fit the tower.</summary>
    private static void Band(IDisplay hud, int width, int y, string text, Color color)
    {
        var lines = TinyFont.Width(text) <= width - 2 ? new[] { text } : text.Split(' ');
        var height = lines.Length * 7 + 2;
        hud.DrawRectangle(0, y - 2, width, height, HudInk, HudInk);
        for (var i = 0; i < lines.Length; i++) TinyFont.DrawCentered(hud, width / 2, y + i * 7, color, lines[i]);
    }

    private static void Put(IDisplay view, int x, int y, int width, Color color)
    {
        if (y < 0 || y > 63) return;
        view.SetPixel(((x % width) + width) % width, y, color);
    }
}
