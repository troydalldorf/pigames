using System.Drawing;
using Core.Display;
using Core.Fonts;
using Delvebound.Bits;

namespace Delvebound;

public partial class DelveboundGame
{
    private readonly float[] campAlb = new float[N * N * 3];
    private readonly List<Part> campParts = new();

    private void InitCampFx()
    {
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
        {
            var off = (int)(Hash(1, y >> 2) % 5);
            var grout = (x + off) % 5 == 0 || (y & 3) == 0;
            var t = 0.76f + 0.42f * H((x + off) / 5, y >> 2);
            var i = (y * N + x) * 3;
            if (grout) { campAlb[i] = 0.12f; campAlb[i + 1] = 0.1f; campAlb[i + 2] = 0.1f; }
            else { campAlb[i] = 0.3f * t; campAlb[i + 1] = 0.27f * t; campAlb[i + 2] = 0.26f * t; }
        }
    }

    private void StepCampFx()
    {
        if (tick % 2 == 0)
            campParts.Add(new Part { X = 30 + Rnd() * 4, Y = 31, Vx = (Rnd() - 0.5f) * 0.1f, Vy = -0.12f - Rnd() * 0.12f, Life = 40, Max = 40, C = (1f, 0.55f, 0.15f), Kind = PK.Ember, Drag = 0.99f });
        for (var i = campParts.Count - 1; i >= 0; i--)
        {
            var p = campParts[i];
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vx *= p.Drag;
            p.Vy *= p.Drag;
            if (p.Kind == PK.Ember) p.Vx += (Rnd() - 0.5f) * 0.03f;
            if (--p.Life <= 0) campParts.RemoveAt(i);
        }
    }

    /// <summary>A burst of light from a seat's item strip, when something is worn, enchanted or melted.</summary>
    private void CampBurst(int id, Color c)
    {
        for (var k = 0; k < 14; k++)
        {
            var a = Rnd() * MathF.PI * 2;
            float x = 32, y = 48;
            if (id == 1) (x, y) = (63 - x, 63 - y);
            campParts.Add(new Part { X = x + (Rnd() - 0.5f) * 30, Y = y, Vx = MathF.Cos(a) * 0.4f, Vy = MathF.Sin(a) * 0.4f, Life = 24, Max = 24, C = F(c), Kind = PK.Glow, Drag = 0.92f });
        }
    }

    private void DrawCamp(IDisplay display)
    {
        // The camp: a fire on flagstones between the two seats, each hero sitting by it.
        Array.Clear(emit);
        Array.Copy(campAlb, alb, alb.Length);
        var flick = 0.9f + 0.07f * MathF.Sin(tick * 0.23f) + 0.05f * MathF.Sin(tick * 0.61f);
        for (var y = 0; y < N; y++)
        for (var x = 0; x < N; x++)
        {
            float dx = x - 32, dy = (y - 31) * 1.2f, d = MathF.Sqrt(dx * dx + dy * dy);
            var k = MathF.Pow(Math.Max(0, 1 - d / 44), 1.6f) * 1.5f * flick + 0.03f;
            var i = (y * N + x) * 3;
            lit[i] = k;
            lit[i + 1] = k * 0.62f;
            lit[i + 2] = k * 0.34f + 0.02f;
        }
        // Logs, stones round the fire, and the heroes.
        for (var k = 0; k < 8; k++)
        {
            PutA(alb, 28 + k, 33, (0.35f, 0.2f, 0.1f));
            PutA(alb, 29 + k, 34 - (k % 3 == 0 ? 1 : 0), (0.28f, 0.16f, 0.08f));
        }
        for (var a = 0; a < 12; a++)
        {
            var t = a / 12f * 6.283f;
            PutA(alb, 32 + (int)MathF.Round(MathF.Cos(t) * 6), 32 + (int)MathF.Round(MathF.Sin(t) * 4), (0.4f, 0.38f, 0.36f));
        }
        DrawCampHero(0, 18, 34, Art.HeroSide, false);
        if (TwoSeats) DrawCampHero(1, 46, 30, Art.HeroSide, true);
        for (var k = 0; k < 24; k++)
        {
            var s = H(k, tick / 3);
            var x = 29 + (int)(H(k, 9) * 7);
            var h = (int)(s * 7) + 1;
            for (var j = 0; j < h; j++) Glow(x, 32 - j, j < 2 ? (1f, 0.85f, 0.4f) : j < 5 ? (1f, 0.45f, 0.1f) : (0.7f, 0.15f, 0.03f), 0.3f);
        }
        foreach (var p in campParts)
        {
            var k = (float)p.Life / p.Max;
            Glow((int)MathF.Round(p.X), (int)MathF.Round(p.Y), p.C, k * (p.Kind == PK.Ember ? 0.7f : 1));
        }
        float sum = 0;
        for (var p = 0; p < N * N; p++)
        {
            var i = p * 3;
            var v = Vignette[p];
            // Under the panels the scene is dimmed, so the writing reads.
            var y = p / N;
            var panel = y >= 38 || (TwoSeats && y <= 25) ? 0.28f : 1;
            int r = (int)Math.Min(255, (alb[i] * lit[i] * panel + emit[i]) * v * 255);
            int g = (int)Math.Min(255, (alb[i + 1] * lit[i + 1] * panel + emit[i + 1]) * v * 255);
            int b = (int)Math.Min(255, (alb[i + 2] * lit[i + 2] * panel + emit[i + 2]) * v * 255);
            sum += (r + g + b) / 3f;
            display.SetPixel(p % N, y, Color.FromArgb(r, g, b));
        }
        FrameMean = sum / (N * N);

        var p2 = new RotatedDisplay(display);
        for (var id = 0; id < SeatCount; id++) DrawCampPanel(id == 0 ? display : p2, id);
        if (!TwoSeats)
        {
            TinyFont.DrawCentered(display, 32, 3, Gold, "DELVEBOUND");
            TinyFont.DrawCentered(display, 32, 10, Color.FromArgb(150, 140, 130), "ROOTCELLAR");
            DrawTier(display, 32, 17, true);
        }
        else
        {
            DrawTier(display, 14, 33, false);
            DrawTier(p2, 14, 33, false);
        }
        DrawBanner(display);
    }

    private void DrawCampHero(int id, int x, int y, string[] rows, bool flip)
    {
        var pal = HeroPal[id];
        (float, float, float)? Pal(char ch) => ch switch
        {
            'H' => pal[0], 'h' => pal[1], 'c' => pal[2], 'C' => pal[3],
            's' => (0.9f, 0.66f, 0.5f), 'e' => (0.08f, 0.07f, 0.07f), 'b' => (0.24f, 0.17f, 0.13f), _ => null,
        };
        var bob = seats[id].Ready && tick / 20 % 2 == 0 ? 1 : 0;
        Sprite(rows, x - 2, y - 6 - bob, flip, Pal, null, 0, 0.12f, F(SeatColor(id)));
        Sprite(new[] { Art.Legs[0] }, x - 2, y - 1, flip, Pal);
    }

    private void DrawTier(IDisplay d, int cx, int y, bool centred)
    {
        var text = $"DANGER {Tier}";
        var c = Tier >= MaxTier ? Gold : Color.FromArgb(210, 200, 190);
        if (centred) TinyFont.DrawCentered(d, cx, y, c, text);
        else TinyFont.Draw(d, 1, y, c, $"TIER {Tier}");
        if (MaxTier > 1 && tick / 15 % 2 == 0)
        {
            var ax = centred ? cx + TinyFont.Width(text) / 2 + 3 : 25;
            if (Tier < MaxTier) TinyFont.Draw(d, ax, y - 1, Color.FromArgb(120, 120, 120), "^");
            if (Tier > 1) TinyFont.Draw(d, ax, y + 3, Color.FromArgb(120, 120, 120), "V");
        }
    }

    private static readonly int[] StripX = { 2, 12, 22, 32, 42, 52 };

    private void DrawCampPanel(IDisplay d, int id)
    {
        var s = seats[id];
        var p = Save.Seats[id];
        var c = SeatColor(id);
        var bump = s.Bump / 20f;

        // Level, experience and sparks.
        TinyFont.Draw(d, 1, 39, c, $"LV{p.Level}");
        var xpN = (int)(p.Xp / (float)Profile.Need(p.Level) * 22);
        for (var k = 0; k < 22; k++)
        {
            d.SetPixel(19 + k, 40, k < xpN ? Gold : Color.FromArgb(30, 24, 8));
            d.SetPixel(19 + k, 41, k < xpN ? Dim(Gold, 0.6f) : Color.FromArgb(20, 16, 6));
        }
        var sparks = p.Sparks.ToString();
        var sx = 63 - TinyFont.Width(sparks);
        TinyFont.Draw(d, sx, 39, Ember, sparks);
        var tw = 0.6f + 0.4f * MathF.Sin(tick * 0.2f);
        d.SetPixel(sx - 3, 41, Dim(Ember, tw));
        d.SetPixel(sx - 3, 40, Dim(Gold, tw * 0.7f));

        // The item strip: four worn items, then the pack.
        var count = 4 + p.Pack.Count;
        var first = Math.Clamp(s.Cursor - 2, 0, Math.Max(0, count - StripX.Length));
        for (var k = 0; k < StripX.Length && first + k < count; k++)
        {
            var e = first + k;
            var item = e < 4 ? p.Worn((Slot)e) : p.Pack[e - 4];
            var x = StripX[k];
            var rc = RarityColor(item.Rarity);
            var sel = e == s.Cursor;
            var bg = Dim(rc, item.Rarity == Rarity.Common ? 0.07f : 0.16f + (sel ? 0.06f * MathF.Sin(tick * 0.2f) : 0));
            for (var j = 0; j < 7; j++)
            for (var i = 0; i < 7; i++)
                d.SetPixel(x + i, 45 + j, bg);
            DrawIcon(d, item, x, 45, id, sel ? 1 + bump * 0.6f : 0.75f);
            if (e < 4) for (var i = 1; i < 6; i++) d.SetPixel(x + i, 53, Dim(c, 0.55f));
            if (e == 3 && first + k + 1 < count) for (var j = 45; j < 52; j++) d.SetPixel(x + 8, j, Color.FromArgb(60, 60, 60));
            if (sel)
            {
                var fc = s.Ready ? Dim(c, 0.4f) : Mix(c, Color.White, 0.3f + 0.3f * MathF.Sin(tick * 0.25f));
                for (var i = -1; i <= 7; i++) { d.SetPixel(x + i, 44, fc); d.SetPixel(x + i, 52, fc); }
                for (var j = 44; j <= 52; j++) { d.SetPixel(x - 1, j, fc); d.SetPixel(x + 7, j, fc); }
                if (s.SalvageHold > 0)
                {
                    var n = s.SalvageHold * 9 / SalvageTicks;
                    for (var i = 0; i < n; i++) d.SetPixel(x - 1 + i, 53, Ember);
                }
            }
        }
        if (first > 0) d.SetPixel(0, 48, Color.FromArgb(120, 120, 120));
        if (first + StripX.Length < count) d.SetPixel(63, 48, Color.FromArgb(120, 120, 120));

        // The chosen item: name and power, then its perks or what it does.
        var cur = s.Cursor < 4 ? p.Worn((Slot)s.Cursor) : p.Pack[Math.Min(p.Pack.Count - 1, s.Cursor - 4)];
        var rcol = RarityColor(cur.Rarity);
        TinyFont.Draw(d, 1, 54, rcol, $"{cur.Name} {cur.Power}");
        if (s.Cursor < 4)
        {
            var cost = Gear.EnchantCost(cur);
            var txt = $"^{cost}";
            TinyFont.Draw(d, 64 - TinyFont.Width(txt), 54, p.Sparks >= cost ? Gold : Color.FromArgb(90, 80, 60), txt);
        }
        else
        {
            var worn = p.Worn(cur.Slot);
            var delta = cur.Power - worn.Power;
            var txt = delta > 0 ? $"+{delta}" : delta == 0 ? "=" : $"{delta}";
            TinyFont.Draw(d, 64 - TinyFont.Width(txt), 54, delta > 0 ? Color.FromArgb(110, 255, 120) : delta == 0 ? Color.FromArgb(150, 150, 150) : Color.FromArgb(255, 90, 80), txt);
        }
        string line;
        Color lc;
        if (s.MsgT > 0) { line = s.Msg; lc = Dim(s.MsgColor, Math.Min(1, s.MsgT / 20f)); }
        else if (cur.Perks.Count > 0) { line = string.Join(" ", cur.Perks.Select(Gear.PerkName)); lc = Color.FromArgb(220, 170, 255); }
        else { line = Describe(cur, p); lc = Color.FromArgb(150, 145, 140); }
        if (line.Length > 16) line = line[..16];
        TinyFont.Draw(d, 1, 59, lc, line);

        if (s.Ready)
        {
            var rc = Mix(Color.FromArgb(110, 255, 120), Color.White, 0.3f + 0.3f * MathF.Sin(tick * 0.15f));
            if (TwoSeats) TinyFont.Draw(d, 43, 33, rc, "READY");
            else TinyFont.DrawCentered(d, 32, 24, rc, "READY");
        }
        else if (!TwoSeats && tick / 30 % 2 == 0) TinyFont.DrawCentered(d, 32, 24, Color.FromArgb(70, 200, 90), "GREEN GO");
    }

    /// <summary>A short line of what a plain item does.</summary>
    private static string Describe(Item item, Profile p)
    {
        var lvl = 1 + 0.03f * (p.Level - 1);
        switch (item.Slot)
        {
            case Slot.Melee: return $"HIT {(int)(Gear.Melee(item.Type).Damage * Gear.Scale(item.Power) * lvl)}";
            case Slot.Ranged: return $"SHOT {(int)(Gear.Ranged(item.Type).Damage * Gear.Scale(item.Power) * lvl)}";
            case Slot.Armour: return $"HP {(int)((40 + 4 * (p.Level - 1)) * Gear.Armour(item.Type).HpMul * Gear.Scale(item.Power))}";
            default: return $"EVERY {Gear.RelicCooldown(item) / 60}S";
        }
    }

    private void DrawIcon(IDisplay d, Item item, int x, int y, int seat, float k)
    {
        var rows = Art.Icons[(int)item.Type];
        var cloth = SeatColor(seat);
        for (var j = 0; j < 7; j++)
        for (var i = 0; i < 7; i++)
        {
            var ch = rows[j][i];
            if (ch == '.') continue;
            var c = ch switch
            {
                'w' => Color.FromArgb(170, 178, 195),
                'W' => Color.FromArgb(235, 240, 250),
                'h' => Color.FromArgb(130, 82, 40),
                'g' => Color.FromArgb(230, 180, 60),
                's' => Color.FromArgb(200, 195, 170),
                'c' => cloth,
                'y' => Color.FromArgb(240, 200, 60),
                'Y' => Color.FromArgb(255, 250, 200),
                'r' => Color.FromArgb(210, 40, 50),
                'R' => Color.FromArgb(255, 140, 140),
                'C' => Color.FromArgb(120, 220, 255),
                _ => Color.White,
            };
            d.SetPixel(x + i, y + j, Dim(c, k));
        }
    }

    // ---------- The spoils ----------

    private void DrawResults(IDisplay display)
    {
        var f = Field!;
        var p2 = new RotatedDisplay(display);
        for (var id = 0; id < f.Heroes.Length; id++)
        {
            var d = id == 0 ? display : p2;
            var h = f.Heroes[id];
            var c = SeatColor(id);
            var y = TwoSeats ? 35 : 14;
            var head = f.Won ? "DELVE CLEAR" : "FALLEN";
            TinyFont.DrawCentered(d, 32, y, f.Won ? Gold : Color.FromArgb(255, 90, 70), head);
            var lines = new List<(string, Color)>
            {
                ($"XP +{h.XpGained}", Gold),
                (h.Levels > 0 ? $"LEVEL {h.Profile.Level} UP" : $"LEVEL {h.Profile.Level}", h.Levels > 0 && tick / 10 % 2 == 0 ? Color.White : c),
                ($"LOOT {h.Found}  KO {h.Kills}", Color.FromArgb(200, 190, 180)),
                ($"SCORE {f.Score}", Color.FromArgb(160, 150, 140)),
            };
            var shown = Math.Min(lines.Count, phaseTicks / 25);
            for (var k = 0; k < shown; k++)
                TinyFont.DrawCentered(d, 32, y + 6 + k * 6, lines[k].Item2, lines[k].Item1);
        }
        fireworks.Draw(display);
    }
}
