using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Skyburst.Bits;

namespace Skyburst;

public partial class SkyburstGame
{
    private readonly Color[,] frame = new Color[64, 64];

    /// <summary>Each show's sky, top and horizon; kept dark so the fireworks carry the light (and the supply).</summary>
    private static readonly (Color Top, Color Low)[] Skies =
    {
        (Color.FromArgb(3, 5, 16), Color.FromArgb(16, 18, 42)),
        (Color.FromArgb(6, 2, 14), Color.FromArgb(26, 9, 30)),
        (Color.FromArgb(2, 2, 10), Color.FromArgb(14, 10, 28)),
    };

    public void Draw(IDisplay display)
    {
        foreach (var p in players) DrawPlayer(display, p);
    }

    private static uint Hash(int a, int b)
    {
        var h = (uint)(a * 73856093 ^ b * 19349663);
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }

    private void DrawPlayer(IDisplay display, Player p)
    {
        var w = p.W;
        var show = showOrder[showIndex];
        var horizon = Horizon;
        var ms = ShowMs;
        var beat = p.Chart.BeatAt(ms);
        var beatFrac = (float)(beat - Math.Floor(beat));
        var pulse = phase == Phase.Show ? MathF.Pow(1 - beatFrac, 3) * (((int)Math.Floor(beat) % 4 + 4) % 4 == 0 ? 1f : 0.6f) : 0;
        var grand = p.GrandUntilMs > ms;
        var pyro = p.Pyro;
        var (top, low) = Skies[show];

        // Sky: gradient, stars, then the fireworks' light.
        for (var y = 0; y < horizon; y++)
        {
            var t = y / (float)horizon;
            var sr = top.R + (low.R - top.R) * t;
            var sg = top.G + (low.G - top.G) * t;
            var sb = top.B + (low.B - top.B) * t;
            if (grand)
            {
                sr += 10 * t;
                sg += 6 * t;
            }
            for (var x = 0; x < w; x++)
            {
                var r = sr;
                var g = sg;
                var b = sb;
                var h = Hash(x + p.Id * 31, y + show * 7);
                if (h % 61 == 0 && y < horizon - 10)
                {
                    var twinkle = (tick / 4 + (int)(h >> 9) % 50) % 50 < 46 ? 1f : 0.3f;
                    var s = (20 + h % 40) * twinkle;
                    r += s; g += s; b += s * 1.1f;
                }
                var (lr, lg, lb) = pyro.Light(x, y, r, g, b);
                frame[x, y] = Color.FromArgb((int)lr, (int)lg, (int)lb);
            }
        }

        // The skyline in front of the sky, lit a little by the flash.
        var lit = (pyro.FlashR + pyro.FlashG + pyro.FlashB) / 3;
        switch (show)
        {
            case 0: DrawHarbour(p, horizon, lit); break;
            case 1: DrawCarnival(p, horizon, lit); break;
            default: DrawCity(p, horizon, lit); break;
        }

        // Below: water that mirrors the sky, rippling; or the carnival's field.
        for (var y = horizon; y < 64; y++)
        for (var x = 0; x < w; x++)
        {
            if (show == 1)
            {
                var grass = 6 + (int)(lit * 30) + (int)(Hash(x, y) % 3);
                frame[x, y] = Color.FromArgb(grass / 2, grass, grass / 2 + 2);
                continue;
            }
            var depth = y - horizon;
            var ripple = (int)MathF.Round(MathF.Sin(y * 1.3f + tick * 0.09f) * Math.Min(1.5f, depth * 0.15f));
            var sx = Math.Clamp(x + ripple, 0, w - 1);
            var sy = Math.Clamp(horizon - 1 - depth, 0, 63);
            var m = frame[sx, sy];
            var k = 0.42f - depth * 0.012f;
            frame[x, y] = Color.FromArgb((int)(m.R * k + 2), (int)(m.G * k + 4), (int)(m.B * k + 10));
        }

        // The horizon pulses on the beat: gold in a grand finale.
        if (phase == Phase.Show)
            for (var x = 0; x < w; x++)
            {
                var c = frame[x, horizon];
                var add = grand ? (90 * pulse, 60 * pulse, 10 * pulse) : (40 * pulse, 40 * pulse, 60 * pulse);
                frame[x, horizon] = Color.FromArgb((int)Math.Min(255, c.R + add.Item1 + 10), (int)Math.Min(255, c.G + add.Item2 + 10), (int)Math.Min(255, c.B + add.Item3 + 14));
            }

        DrawCrowd(p, lit);

        var view = new SkyView(display, p.Id, Duel);
        if (p.Shake > 0)
        {
            var a = p.Shake > 6 ? 2 : 1;
            view.OffsetX = random.Next(-a, a + 1);
            view.OffsetY = random.Next(-a, a + 1);
        }
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < w; x++)
            view.SetPixel(x, y, frame[x, y]);
        view.OffsetX = view.OffsetY = 0;

        if (phase == Phase.Show && !p.Out) DrawRockets(view, p, ms, pulse);
        DrawWords(view, p);
        DrawHud(view, p, ms);
        DrawOverlay(view, p, ms, beat, beatFrac);
    }

    private void Put(int x, int y, Color c, int w)
    {
        if (x >= 0 && x < w && y >= 0 && y < 64) frame[x, y] = c;
    }

    private static Color Lift(Color c, float lit, float amount = 120) =>
        Color.FromArgb((int)Math.Min(255, c.R + lit * amount), (int)Math.Min(255, c.G + lit * amount), (int)Math.Min(255, c.B + lit * amount * 1.1f));

    private void DrawHarbour(Player p, int horizon, float lit)
    {
        var w = p.W;
        // Low hills across the bay, a lighthouse on the point with its lamp turning.
        var hill = Lift(Color.FromArgb(6, 8, 18), lit, 60);
        for (var x = 0; x < w; x++)
        {
            var hx = x * 64f / w;
            var height = 3 + MathF.Sin(hx * 0.11f + 1) * 2 + MathF.Sin(hx * 0.27f) * 1.2f;
            for (var y = horizon - (int)height; y < horizon; y++) Put(x, y, hill, w);
        }
        var lx = w - 6;
        var tower = Lift(Color.FromArgb(24, 22, 30), lit);
        for (var y = horizon - 12; y < horizon - 3; y++) Put(lx, y, tower, w);
        for (var y = horizon - 12; y < horizon - 3; y += 3) Put(lx, y, Lift(Color.FromArgb(70, 20, 24), lit), w);
        var lampOn = tick % 120 < 60;
        Put(lx, horizon - 13, lampOn ? Color.FromArgb(255, 230, 150) : Color.FromArgb(90, 70, 40), w);
        if (lampOn)
        {
            var reach = tick % 60 / 6;
            var dir = tick % 120 < 30 ? -1 : 1;
            for (var i = 1; i < reach; i++)
            {
                var x = lx + dir * i;
                var c = frame[Math.Clamp(x, 0, w - 1), horizon - 13];
                Put(x, horizon - 13, Color.FromArgb(Math.Min(255, c.R + 40 - i * 3), Math.Min(255, c.G + 34 - i * 3), Math.Min(255, c.B + 20 - i * 2)), w);
            }
        }
        // The firing barge.
        for (var x = (int)(w * 0.12f); x < w * 0.88f; x++) Put(x, horizon, Lift(Color.FromArgb(14, 12, 16), lit, 50), w);
    }

    private void DrawCarnival(Player p, int horizon, float lit)
    {
        var w = p.W;
        // A turning wheel with lights on its rim, and striped tents.
        var radius = w * 0.17f;
        var cx = w * 0.24f;
        var cy = horizon - radius - 2;
        var frameColor = Lift(Color.FromArgb(30, 22, 40), lit);
        var turn = tick * 0.006f;
        for (var s = 0; s < 8; s++)
        {
            var a = turn + s * MathF.Tau / 8;
            for (var r = 0f; r < radius; r += 0.7f)
                Put((int)MathF.Round(cx + MathF.Cos(a) * r), (int)MathF.Round(cy + MathF.Sin(a) * r), frameColor, w);
        }
        var rimLights = new[] { Color.FromArgb(150, 50, 80), Color.FromArgb(150, 120, 40), Color.FromArgb(50, 110, 150) };
        var n = (int)(radius * 5);
        for (var i = 0; i < n; i++)
        {
            var a = turn + i * MathF.Tau / n;
            var on = (i + tick / 10) % 3 != 0;
            Put((int)MathF.Round(cx + MathF.Cos(a) * radius), (int)MathF.Round(cy + MathF.Sin(a) * radius), on ? rimLights[i % 3] : frameColor, w);
        }
        for (var y = (int)cy; y < horizon; y++)
        {
            Put((int)(cx - (y - cy) * 0.5f), y, frameColor, w);
            Put((int)(cx + (y - cy) * 0.5f), y, frameColor, w);
        }
        foreach (var (fx, size) in new[] { (0.62f, 6), (0.8f, 8) })
        {
            var tx = (int)(w * fx);
            var s = Duel ? size * 2 / 3 : size;
            for (var row = 0; row <= s; row++)
            for (var dx = -row; dx <= row; dx++)
            {
                var stripe = ((dx + 40) / 2) % 2 == 0;
                Put(tx + dx, horizon - s + row - 1, Lift(stripe ? Color.FromArgb(70, 16, 26) : Color.FromArgb(56, 46, 50), lit), w);
            }
            Put(tx, horizon - s - 2, Color.FromArgb(200, 170, 60), w);
        }
        // A string of bulbs over the field.
        for (var x = 0; x < w; x++)
        {
            var sag = (int)MathF.Round(MathF.Sin(x * MathF.PI / (w / 2f)) * MathF.Sin(x * MathF.PI / (w / 2f)) * 2);
            if (x % 4 == 2) Put(x, horizon - 18 + sag, (x / 4 + tick / 20) % 2 == 0 ? Color.FromArgb(160, 130, 60) : Color.FromArgb(60, 40, 20), w);
        }
    }

    private void DrawCity(Player p, int horizon, float lit)
    {
        var w = p.W;
        // Towers with lit windows and a clock tower in the middle; the river runs in front.
        var r = new Random(7 + p.Id);
        var body = Lift(Color.FromArgb(10, 10, 20), lit, 70);
        var x = 0;
        while (x < w)
        {
            var bw = 3 + r.Next(4);
            var height = 6 + r.Next(Duel ? 10 : 14);
            for (var bx = x; bx < x + bw && bx < w; bx++)
            for (var y = horizon - height; y < horizon; y++)
            {
                var window = (bx - x) % 2 == 1 && (y - horizon) % 2 == 0 && Hash(bx, y) % 5 < 2;
                Put(bx, y, window ? Color.FromArgb(110, 86, 40) : body, w);
            }
            x += bw + (r.Next(3) == 0 ? 1 : 0);
        }
        var cx = w / 2;
        var tower = Lift(Color.FromArgb(18, 16, 26), lit, 70);
        for (var y = horizon - 24; y < horizon; y++)
        for (var dx = -2; dx <= 2; dx++)
            Put(cx + dx, y, tower, w);
        Put(cx, horizon - 25, tower, w);
        Put(cx, horizon - 26, tower, w);
        // The clock face, its hand going round.
        var face = Color.FromArgb(150, 140, 100);
        for (var dy = -1; dy <= 1; dy++)
        for (var dx = -1; dx <= 1; dx++)
            Put(cx + dx, horizon - 20 + dy, face, w);
        var hand = tick / 30 % 8;
        var (hx, hy) = hand switch { 0 => (0, -1), 1 => (1, -1), 2 => (1, 0), 3 => (1, 1), 4 => (0, 1), 5 => (-1, 1), 6 => (-1, 0), _ => (-1, -1) };
        Put(cx + hx, horizon - 20 + hy, Color.FromArgb(30, 24, 20), w);
        Put(cx, horizon - 20, Color.FromArgb(30, 24, 20), w);
    }

    private void DrawCrowd(Player p, float lit)
    {
        var w = p.W;
        // A row of heads along the bottom, in front of everything; they jump when the show's good.
        var shade = Lift(Color.FromArgb(4, 4, 8), lit, 50);
        var arms = Lift(Color.FromArgb(10, 8, 14), lit, 60);
        for (var head = 0; head * 3 < w + 3; head++)
        {
            var hx = head * 3 + (int)(Hash(head, 5) % 2) - 1;
            var tall = (int)(Hash(head, 9) % 2);
            var jumping = p.CrowdJump > 0.05f && Hash(head, tick / 7) % 100 < p.CrowdJump * 80;
            var top = 61 - tall - (jumping ? 1 : 0);
            Put(hx, top, shade, w);
            Put(hx + 1, top, shade, w);
            for (var y = top + 1; y < 64; y++)
            for (var dx = -1; dx <= 2; dx++)
                Put(hx + dx, y, shade, w);
            if (jumping && Hash(head, 3) % 2 == 0)
            {
                Put(hx - 1, top - 1, arms, w);
                Put(hx + 2, top - 1, arms, w);
            }
        }
    }

    private void DrawRockets(SkyView view, Player p, double ms, float pulse)
    {
        var chart = p.Chart;
        var ringMs = Math.Min(chart.FlightMs * 0.75, 800);
        var horizon = Horizon;

        // Mortars glow in their colour when their rocket is about to go, and pulse on the beat.
        foreach (var lane in new[] { Lane.Red, Lane.Green, Lane.Blue })
        {
            var next = chart.Notes.FirstOrDefault(n => n.Lane == lane && !n.Judged && n.TimeMs - chart.FlightMs - ms < chart.BeatMs);
            var mx = (int)MathF.Round(MortarX(p, lane));
            var c = LaneColor(lane);
            var k = next != null ? 0.45f + pulse * 0.4f : 0.12f + pulse * 0.12f;
            view.SetPixel(mx, horizon - 1, Dim(c, k));
            view.SetPixel(mx - 1, horizon, Dim(c, k * 0.6f));
            view.SetPixel(mx + 1, horizon, Dim(c, k * 0.6f));
        }

        foreach (var n in chart.Notes)
        {
            if (n.TimeMs - ms > chart.FlightMs) break;
            var color = LaneColor(n.Lane);
            var bx = n.X * p.W;

            // A willow's fuse: how long to hold, burning down once it's lit.
            if (n.Hold && (!n.Judged || n.Holding))
            {
                var length = (float)((n.EndMs - Math.Max(ms, n.TimeMs)) / chart.BeatMs * 3);
                for (var i = 2; i < 2 + length; i += 2)
                    view.SetPixel((int)MathF.Round(bx), (int)MathF.Round(n.Y + i), Dim(Fireworks.Gold, n.Holding ? 0.75f : 0.35f));
            }
            if (n.Judged) continue;

            var (x, y) = RocketAt(p, n, ms);
            var remaining = n.TimeMs - ms;
            if (remaining < ringMs && remaining > -OkMs)
            {
                // The ring closes on the burst point at the moment to fire.
                var f = (float)Math.Max(0, remaining / ringMs);
                var radius = 1.5f + 10 * f * p.Pyro.Scale + (p.Pyro.Scale < 1 ? 1 : 0);
                var points = Math.Max(10, (int)(radius * 4));
                var k = remaining < PerfectMs ? 0.95f : 0.25f + 0.5f * (1 - f);
                for (var i = 0; i < points; i++)
                {
                    var a = i * MathF.Tau / points + (float)(ms / 900);
                    if (i % 2 == 1 && radius > 3) continue;
                    view.SetPixel((int)MathF.Round(bx + MathF.Cos(a) * radius), (int)MathF.Round(n.Y + MathF.Sin(a) * radius), Dim(color, k));
                }
            }
            // The rocket: a white-hot head with its colour behind it.
            view.SetPixel((int)MathF.Round(x), (int)MathF.Round(y), Color.White);
            view.SetPixel((int)MathF.Round(x), (int)MathF.Round(y) + 1, n.Lane == Lane.Up ? Color.FromArgb(200, 200, 220) : color);
            if (n.Lane == Lane.Up && remaining < ringMs)
            {
                // A bang wants the stick: a little arrow over it.
                var ax = (int)MathF.Round(bx);
                var ay = (int)MathF.Round(n.Y) - 14;
                var k = remaining < PerfectMs ? 1f : 0.5f;
                view.SetPixel(ax, ay, Dim(Color.White, k));
                view.SetPixel(ax - 1, ay + 1, Dim(Color.White, k));
                view.SetPixel(ax + 1, ay + 1, Dim(Color.White, k));
                view.SetPixel(ax, ay + 1, Dim(Color.White, k));
                view.SetPixel(ax, ay + 2, Dim(Color.White, k));
            }
        }
    }

    private static void DrawWords(SkyView view, Player p)
    {
        foreach (var (text, x, y, color, life) in p.Words)
        {
            var c = life < 10 ? Dim(color, life / 10f) : color;
            var left = (int)MathF.Round(x - TinyFont.Width(text) / 2f);
            left = Math.Clamp(left, 1, Math.Max(1, p.W - 1 - TinyFont.Width(text)));
            TinyFont.Draw(view, left, Math.Clamp((int)MathF.Round(y), 0, 58), c, text);
        }
    }

    private void DrawHud(SkyView view, Player p, double ms)
    {
        var w = p.W;
        TinyFont.Draw(view, 2, 1, Color.FromArgb(120, 120, 150), p.Score.ToString());
        if (p.Combo >= 5)
        {
            var multiplier = 1 + Math.Min(p.Combo, 30) / 10;
            var text = multiplier > 1 ? $"X{multiplier}" : p.Combo.ToString();
            TinyFont.Draw(view, w - 2 - TinyFont.Width(text), 1, multiplier >= 4 ? Fireworks.Gold : Color.FromArgb(150, 130, 90), text);
        }

        // Cheer on the right edge, grand on the left: 30 pixels tall each.
        const int top = 9, height = 30;
        var cheer = (int)MathF.Round(p.Cheer / 100 * height);
        var cheerColor = p.Cheer < 25 ? Color.FromArgb(200, 40, 30) : p.Cheer < 60 ? Color.FromArgb(200, 160, 30) : Color.FromArgb(40, 200, 80);
        if (p.Cheer < 25 && tick % 20 < 10) cheerColor = Dim(cheerColor, 0.4f);
        for (var i = 0; i < height; i++)
            view.SetPixel(w - 1, top + height - 1 - i, i < cheer ? cheerColor : Color.FromArgb(14, 14, 20));
        var grandOn = p.GrandUntilMs > ms;
        var grand = grandOn ? (int)MathF.Round((float)((p.GrandUntilMs - ms) / (GrandBeats * p.Chart.BeatMs)) * height) : (int)MathF.Round(p.Grand * height);
        var full = p.Grand >= 1 && !grandOn;
        var grandColor = full && tick % 16 < 8 ? Color.White : Fireworks.Gold;
        for (var i = 0; i < height; i++)
            view.SetPixel(0, top + height - 1 - i, i < grand ? Dim(grandColor, grandOn || full ? 1 : 0.6f) : Color.FromArgb(14, 12, 8));
        if (full && phase == Phase.Show && tick % 40 < 30)
        {
            var text = Duel ? "DOWN!" : "STICK DOWN";
            TinyFont.Draw(view, (w - TinyFont.Width(text)) / 2, 41, Fireworks.Gold, text);
        }
    }

    private void DrawOverlay(SkyView view, Player p, double ms, double beat, float beatFrac)
    {
        var w = p.W;
        if (phase == Phase.Show && beat < 0)
        {
            var countIn = Chart.CountInBeats;
            var b = (int)Math.Floor(beat) + countIn;
            if (b < countIn - 4)
            {
                // The show's name and its number, while the first rockets climb.
                var name = CurrentShow.Name;
                TinyFont.Draw(view, (w - TinyFont.Width(name)) / 2, 16, Color.FromArgb(230, 220, 255), name);
                var sub = $"{showIndex + 1}/{showOrder.Length}";
                TinyFont.Draw(view, (w - TinyFont.Width(sub)) / 2, 24, Color.FromArgb(110, 100, 140), sub);
            }
            else
            {
                // A count-in you can see: 4, 3, 2, 1, each flashing on its beat.
                var digit = (countIn - b).ToString();
                var k = 0.35f + 0.65f * MathF.Pow(1 - beatFrac, 2);
                var scale = Duel ? 2 : 3;
                TinyFont.Draw(view, (w - TinyFont.Width(digit, scale)) / 2, 12, Dim(Color.White, k), digit, scale);
            }
        }

        if (phase != Phase.Results) return;
        var t = tick - phaseTick;
        var head = p.Out ? "BOOED" : CurrentShow.Name;
        TinyFont.Draw(view, (w - TinyFont.Width(head)) / 2, 12, p.Out ? Color.FromArgb(255, 80, 60) : Color.FromArgb(230, 220, 255), head);
        if (t > 30)
        {
            var hits = p.Grades.Select((g, i) => g - p.ShowStartGrades[i]).ToArray();
            var all = hits[1] + hits[2] + hits[3] + hits[4];
            var pct = all == 0 ? 0 : (int)Math.Round(100.0 * (hits[1] + hits[2] * 0.7 + hits[3] * 0.4) / all);
            var line = $"HITS {pct}%";
            if (line.Length * 4 - 1 > w) line = $"{pct}%";
            TinyFont.Draw(view, (w - TinyFont.Width(line)) / 2, 22, Color.FromArgb(160, 160, 200), line);
        }
        if (t > 60 && !p.Out)
        {
            var bonus = $"+{p.Bonus}";
            TinyFont.Draw(view, (w - TinyFont.Width(bonus)) / 2, 30, Color.FromArgb(60, 200, 90), bonus);
        }
        if (t > 90)
        {
            var total = p.ShowScore.ToString();
            TinyFont.Draw(view, (w - TinyFont.Width(total)) / 2, 38, Fireworks.Gold, total);
        }
    }
}
