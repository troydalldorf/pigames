using System.Drawing;
using System.Numerics;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Round42.Bits;

namespace Round42;

public sealed partial class Round42Game
{
    private static readonly Color Ice = Color.FromArgb(92, 243, 255);
    private static readonly Color Hull = Color.FromArgb(51, 112, 195);
    private static readonly Color Amber = Color.FromArgb(255, 179, 64);
    private static readonly Color Orchid = Color.FromArgb(212, 102, 255);
    private static readonly Color Coral = Color.FromArgb(255, 83, 103);
    private static readonly Color Ink = Color.FromArgb(9, 14, 32);
    private static readonly Color Steel = Color.FromArgb(47, 71, 108);
    private static readonly Color[] AlienColors = { Coral, Orchid, Amber };
    private static readonly string[][] Drones =
    {
        new[] { "1...1", ".121.", "12221", ".1.1." },
        new[] { "..2..", ".121.", "12221", "1...1" },
        new[] { ".111.", "12121", "11111", ".2.2." }
    };
    private static readonly string[][] Titans =
    {
        new[] { "11.........11", "1211.....1121", "11211.2.11211", ".11112121111.", "..112222211..", ".11..121..11.", ".1....2....1." },
        new[] { "...1111111...", ".11221112211.", "11111...11111", "1211..2..1121", "11111...11111", ".11221112211.", "...1111111..." },
        new[] { "......2......", ".11..121..11.", "..111222111..", "1112222222111", "..111222111..", ".11..121..11.", "......2......" }
    };

    public void Draw(IDisplay display)
    {
        var d = new OffsetDisplay(display);
        shake.Apply(d);
        space.Draw(d);
        if (phase == Phase.Title)
        {
            DrawTitle(display);
            return;
        }

        if (phase == Phase.Approach && IsBoss) DrawBossEntry(d);
        if (phase is Phase.Combat or Phase.Warp or Phase.Cleared or Phase.Lost or Phase.Won)
        {
            if (IsWarp) DrawTunnel(d);
            DrawSweep(d);
            DrawGlows(d);
            trails.Draw(d);
            foreach (var a in fleet) DrawAlien(d, a);
            DrawShots(d);
            foreach (var b in bolts) b.Draw(d);
            if (lives > 0 && phase != Phase.Won) DrawPlayer(d);
        }
        else DrawGlows(d);
        debris.Draw(d);
        sparks.Draw(d);
        foreach (var r in rings) r.Draw(d);
        fireworks.Draw(d);
        pops.Draw(d);
        DrawHud(display);
        switch (phase)
        {
            case Phase.Approach:
                if (IsBoss) DrawWarning(display);
                else
                {
                    TinyFont.DrawCentered(display, 32, 18, Ice, $"ROUND {round:00}");
                    TinyFont.DrawCentered(display, 32, 29, Amber, EncounterName);
                    if (IsWarp) TinyFont.DrawCentered(display, 32, 40, Ice, "STEER TO EXIT");
                    else DrawShip(display, 32, 46);
                }
                break;
            case Phase.Cleared:
                if (round % 6 == 0) DrawSectorMap(display);
                else if (IsBoss) DrawBanner(display, BossName + " DOWN", Ice, 44); // below the blast, not over it
                else DrawBanner(display, IsWarp ? "WARP CLEAR" : "ROUND CLEAR", Ice);
                break;
            case Phase.Lost:
                DrawBanner(display, "SIGNAL LOST", Coral);
                break;
            case Phase.Won:
                if (age > 24)
                {
                    DrawLogo(display, sheen: true);
                    TinyFont.DrawCentered(display, 32, 42, Ice, "SECTOR CLEARED");
                }
                break;
        }
        if (demo) DrawDemoCaption(display);
    }

    private string BossName => round switch { 13 => "MOTH", 27 => "SUN EATER", _ => "STAR" };

    private void DrawHud(IDisplay d)
    {
        d.DrawRectangle(0, 0, 64, 7, Ink, Ink);
        TinyFont.Draw(d, 1, 1, Ice, $"R{round:00}");
        string points = demo ? "DEMO" : FinalScore.ToString("D5");
        TinyFont.Draw(d, 63 - TinyFont.Width(points), 1, Color.WhiteSmoke, points);
        d.DrawRectangle(0, 57, 64, 7, Ink, Ink);
        if (demo) return;
        TinyFont.Draw(d, 1, 58, Ice, $"^{lives}");
        // A held phasor charge breathes, so you remember it's there.
        var charge = charges > 0 ? Blend(Orchid, Color.White, 0.5f + 0.5f * MathF.Sin(frame * 0.15f)) : Steel;
        TinyFont.Draw(d, 63 - TinyFont.Width($"P{charges}"), 58, charge, $"P{charges}");
        for (int i = 0; i < 7; i++)
        {
            int x = 18 + i * 4;
            d.DrawLine(x, 60, x + 2, 60, i <= (round - 1) / 6 ? Amber : Steel);
        }
    }

    private static void DrawBanner(IDisplay d, string text, Color color, int top = 26)
    {
        d.DrawRectangle(2, top, 60, 13, Steel, Ink);
        TinyFont.DrawCentered(d, 32, top + 4, color, text);
    }

    // Every six rounds: how far along the road to the Last Star you are.
    private void DrawSectorMap(IDisplay d)
    {
        var sector = round / 6;
        d.DrawRectangle(2, 21, 60, 23, Steel, Ink);
        TinyFont.DrawCentered(d, 32, 24, Ice, $"SECTOR {sector} CLEAR");
        for (var i = 0; i < 7; i++)
        {
            int x = 8 + i * 8, y = 36;
            if (i < 6) d.DrawLine(x + 1, y, x + 7, y, i < sector ? Hull : Steel);
            if (i == 6)
            {
                var star = Blend(Coral, Color.White, (frame / 4) % 2 * 0.5f);
                d.SetPixel(x, y, Color.White);
                d.SetPixel(x - 1, y, star); d.SetPixel(x + 1, y, star);
                d.SetPixel(x, y - 1, star); d.SetPixel(x, y + 1, star);
                continue;
            }
            var node = i < sector ? Amber : i == sector ? Blend(Ice, Color.White, age % 8 < 4 ? 0.6f : 0) : Steel;
            d.DrawRectangle(x - 1, y - 1, 2, 2, node, node);
        }
    }

    // Slanted, striped numerals modelled as scan lines, like the title cards on CGA.
    private static readonly string[] Logo =
    {
        "##...##..#######", "##...##.......##", "##...##.......##",
        "#######..#######", ".....##..##.....", ".....##..##.....", ".....##..#######"
    };

    private void DrawLogo(IDisplay d, bool sheen)
    {
        for (int y = 0; y < Logo.Length * 3; y++)
        {
            var band = y switch
            {
                < 3 => Color.WhiteSmoke, < 9 => Ice, < 11 => Hull,
                < 13 => Steel, < 16 => Coral, _ => Amber
            };
            for (int col = 0; col < Logo[y / 3].Length; col++)
            {
                if (Logo[y / 3][col] != '#') continue;
                int x = 5 + col * 3 + (20 - y) / 4;
                for (var i = 0; i < 3; i++)
                {
                    var c = band;
                    // A glint of light runs across the numerals every few seconds.
                    if (sheen)
                    {
                        var k = ((x + i) - y * 0.6f - frame * 1.2f) % 90;
                        if (k < 0) k += 90;
                        if (k < 3) c = Blend(c, Color.White, 0.75f);
                    }
                    d.SetPixel(x + i, 14 + y, c);
                }
            }
        }
    }

    private void DrawTitle(IDisplay d)
    {
        TinyFont.DrawCentered(d, 32, 5, Ice, "R O U N D");
        DrawLogo(d, sheen: true);
        d.DrawLine(3, 38, 60, 38, Steel);
        TinyFont.DrawCentered(d, 32, 42, Color.PaleGreen, "GREEN FIRE");
        TinyFont.DrawCentered(d, 32, 49, Ice, "BLUE PHASOR");
        TinyFont.DrawCentered(d, 32, 58, ColorFx.Pulse(Amber, Color.Wheat, frame, 16), "GREEN TO LAUNCH");
    }

    private void DrawDemoCaption(IDisplay d) =>
        TinyFont.DrawCentered(d, 32, 58, ColorFx.Pulse(Amber, Color.Wheat, frame, 16), "GREEN TO LAUNCH");

    private void DrawShip(IDisplay d, int x, int y)
    {
        d.DrawLine(x, y + 2, x, y + 3 + frame / 3 % 2, Amber);
        d.DrawLine(x - 3, y + 2, x, y - 2, Hull);
        d.DrawLine(x + 3, y + 2, x, y - 2, Hull);
        d.DrawLine(x - 2, y + 1, x + 2, y + 1, Ice);
        d.DrawLine(x, y - 3, x, y, Color.WhiteSmoke);
        d.SetPixel(x, y - 1, Ice);
    }

    private void DrawPlayer(IDisplay d)
    {
        int x = (int)MathF.Round(ship.X), y = (int)MathF.Round(ship.Y);
        // Respawn: the ship arrives down a beam from above.
        if (respawnBeam > 0)
        {
            var k = respawnBeam / 12f;
            for (var by = 8; by < y; by++)
            {
                d.SetPixel(x, by, Dim(Ice, 0.45f * k));
                if (by % 2 == frame % 2) { d.SetPixel(x - 1, by, Dim(Ice, 0.18f * k)); d.SetPixel(x + 1, by, Dim(Ice, 0.18f * k)); }
            }
        }
        // While invulnerable a shimmering shield shows instead of the ship blinking.
        if (invulnerable > 0)
        {
            var r = 5 + 0.5f * MathF.Sin(frame * 0.5f);
            var fade = Math.Min(1, invulnerable / 15f);
            for (var i = 0; i < 26; i++)
            {
                var a = i * MathF.Tau / 26 + frame * 0.1f;
                var bright = (i + frame) % 7 == 0 ? 0.6f : 0.22f;
                d.SetPixel((int)MathF.Round(x + MathF.Cos(a) * r), (int)MathF.Round(y + MathF.Sin(a) * r), Dim(Ice, bright * fade));
            }
        }
        DrawShip(d, x, y);
    }

    private void DrawShots(IDisplay d)
    {
        foreach (var s in shots)
        {
            int x = (int)s.Pos.X, y = (int)s.Pos.Y;
            if (s.Friendly)
            {
                d.SetPixel(x, y + 3, Dim(Hull, 0.4f));
                d.DrawLine(x, y, x, y + 2, Hull);
            }
            else d.SetPixel(x, y - 1, Coral);
            d.SetPixel(x, y, s.Friendly ? Ice : Amber);
        }
    }

    // Soft light that sits under the sprites: blasts, pellet halos, the boss's glow and laser.
    private void DrawGlows(IDisplay d)
    {
        foreach (var f in flashes) Disc(d, f.X, f.Y, f.Radius * (0.6f + f.Life / 7f), f.Color, 0.7f * Math.Min(1, f.Life / 3f));
        foreach (var s in shots)
        {
            if (s.Friendly) continue;
            int x = (int)s.Pos.X, y = (int)s.Pos.Y;
            var halo = Dim(Amber, 0.22f);
            d.SetPixel(x - 1, y, halo); d.SetPixel(x + 1, y, halo); d.SetPixel(x, y + 1, halo);
        }
        if (supernova > 0 && fallenBoss != null)
            Disc(d, fallenBossAt.X, fallenBossAt.Y, 6 + (10 - supernova) * 2.2f, Color.White, 0.45f * supernova / 10f);
        if (!IsBoss || fleet.Count == 0) return;
        var boss = fleet[0];
        int bx = (int)MathF.Round(boss.Pos.X), by = (int)MathF.Round(boss.Pos.Y);
        switch (boss.Kind)
        {
            case 1:
                // Sun Eater's corona.
                for (var i = 0; i < 40; i++)
                {
                    var a = i * MathF.Tau / 40 + frame * 0.04f;
                    var r = 9 + 1.2f * MathF.Sin(i * 3 + frame * 0.3f);
                    d.SetPixel((int)(bx + MathF.Cos(a) * r), (int)(by + MathF.Sin(a) * r * 0.7f), Dim(Amber, 0.25f));
                }
                break;
            case 2:
                Disc(d, bx, by, 10, Amber, 0.18f + 0.06f * MathF.Sin(frame * 0.2f));
                break;
        }
        if (laserX < 0) return;
        if (LaserFiring)
        {
            for (var y = by + 5; y < 57; y++)
            {
                d.SetPixel(laserX - 2, y, Dim(Coral, 0.3f));
                d.SetPixel(laserX + 2, y, Dim(Coral, 0.3f));
            }
        }
        else
        {
            // The charge builds: the aim line brightens and an orb swells under the boss.
            var charge = Math.Clamp((LaserTick - 54) / 24f, 0, 1);
            for (var y = by + 5; y < 57; y++) d.SetPixel(laserX, y, Dim(Coral, 0.12f + 0.2f * charge));
            Disc(d, bx, by + 5, 1.5f + 2.5f * charge, Coral, 0.5f + 0.4f * charge);
        }
    }

    private void DrawSweep(IDisplay d)
    {
        if (!sweep.Active) return;
        for (var y = 8; y < 57; y++)
        {
            var k = sweep.Intensity(y);
            if (k <= 0) continue;
            for (var x = 0; x < 64; x++) d.SetPixel(x, y, Dim(sweep.Color, 0.35f * k));
        }
    }

    private Color AlienColor(Alien a) => AlienColors[(a.Kind + (IsBoss ? 0 : round / 7)) % AlienColors.Length];

    // The drone that will peel off next, if it is close: the same pick FlyFleet will make.
    private Alien? NextDiver()
    {
        if (IsBoss || phase != Phase.Combat || fleet.Count == 0) return null;
        int interval = Math.Max(43, 115 - round * 2);
        var next = (age / interval + 1) * interval;
        if (next - age > 12) return null;
        var diver = fleet[(next / interval * 7) % fleet.Count];
        return diver.DiveTime == 0 ? diver : null;
    }

    private void DrawAlien(IDisplay d, Alien a)
    {
        int x = (int)MathF.Round(a.Pos.X), y = (int)MathF.Round(a.Pos.Y);
        var body = a.Flash > 0 ? Color.White : AlienColor(a);
        if (!IsBoss && a == NextDiver() && frame / 2 % 2 == 0) body = Blend(Coral, Color.White, 0.3f);
        var hpLost = 0f;
        if (IsBoss)
        {
            hpLost = 1 - a.Hp / (float)BossHealth;
            if (a.Flash == 0 && a.Hp * 2 <= BossHealth) body = Blend(body, Color.White, 0.2f + 0.2f * MathF.Sin(frame * 0.4f));
            int hpWidth = Math.Clamp((42 * a.Hp + BossHealth - 1) / BossHealth, 1, 42);
            d.DrawLine(11, 9, 52, 9, Steel);
            d.DrawLine(11, 9, 10 + hpWidth, 9, a.Flash > 0 ? Color.White : AlienColor(a));
            if (laserX >= 0)
            {
                if (LaserFiring)
                {
                    d.DrawLine(x, y, laserX, y + 5, Coral);
                    for (var ly = y + 5; ly < 57; ly++)
                    {
                        d.SetPixel(laserX - 1, ly, Coral);
                        d.SetPixel(laserX + 1, ly, Coral);
                        d.SetPixel(laserX, ly, Color.White);
                    }
                }
                else
                {
                    for (int i = y + 5 + frame % 4; i < 57; i += 4)
                        d.SetPixel(laserX, i, Coral);
                }
            }
        }
        if (gunner == a)
        {
            d.SetPixel(x - 1, y + 2, Coral);
            d.SetPixel(x + 1, y + 2, Coral);
            d.SetPixel(x, y + 3, ColorFx.Pulse(Amber, Color.White, frame, 2));
        }
        var sprite = IsBoss ? Titans[a.Kind] : Drones[a.Kind];
        int w = sprite[0].Length;
        for (int row = 0; row < sprite.Length; row++)
        for (int col = 0; col < w; col++)
        {
            char cell = sprite[row][col];
            if (cell == '.') continue;
            var color = cell == '2' ? Color.WhiteSmoke : body;
            if (!IsBoss && row == 3 && frame / 7 % 2 == 0) color = ColorFx.Dim(color, 0.4f);
            if (IsBoss && a.Flash == 0)
            {
                // Glass catches the light as it turns; damage cracks the hull at two thirds and one third.
                var k = ((col + row) - frame * 0.5f) % 18;
                if (k < 0) k += 18;
                if (a.Kind == 0 && k < 2) color = Blend(color, Color.White, 0.7f);
                var crack = (col * 37 + row * 91) % 100 / 100f;
                if (hpLost > 0.33f && crack < (hpLost - 0.3f) * 0.55f) color = Dim(color, 0.3f);
            }
            d.SetPixel(x + col - w / 2, y + row - sprite.Length / 2, color);
        }
    }

    // The boss slides in from the top while the WARNING card shows.
    private void DrawBossEntry(IDisplay d)
    {
        if (age < 22 || fleet.Count == 0) return;
        var boss = fleet[0];
        var t = Math.Min(1, (age - 22) / 18f);
        var y = (int)MathF.Round(-6 + (boss.Pos.Y + 6) * (1 - (1 - t) * (1 - t)));
        var sprite = Titans[boss.Kind];
        int w = sprite[0].Length;
        for (int row = 0; row < sprite.Length; row++)
        for (int col = 0; col < w; col++)
        {
            if (sprite[row][col] == '.') continue;
            d.SetPixel((int)boss.Pos.X + col - w / 2, y + row - sprite.Length / 2, sprite[row][col] == '2' ? Color.WhiteSmoke : AlienColor(boss));
        }
    }

    private void DrawWarning(IDisplay d)
    {
        TinyFont.DrawCentered(d, 32, 40, Amber, EncounterName);
        TinyFont.DrawCentered(d, 32, 48, Ice, $"ROUND {round:00}");
        if (age >= 26) return;
        for (var x = 0; x < 64; x++)
        {
            var stripe = (x + age) / 3 % 2 == 0;
            d.SetPixel(x, 11, stripe ? Coral : Ink);
            d.SetPixel(x, 21, stripe ? Ink : Coral);
        }
        if (age / 4 % 2 == 0) TinyFont.DrawCentered(d, 32, 14, Coral, "WARNING");
    }

    // Gates come out of the vanishing point small and dim and grow as they near. From row 35 down,
    // where the ship can be, they are drawn at full size exactly where they collide.
    private static (float Y, float Scale) Perspective(float gateY)
    {
        if (gateY >= 35) return (gateY, 1);
        var u = Math.Max(0, gateY - 8);
        return (14 + 0.556f * u + 6f / 729 * u * u, 0.12f + 0.88f * MathF.Pow(u / 27, 1.5f));
    }

    private void DrawTunnel(IDisplay d)
    {
        var rail = Color.FromArgb(34, 27, 69);
        foreach (var (ex, ey) in new[] { (0, 56), (63, 56), (16, 56), (47, 56) })
        {
            d.DrawLine(Space.VanishX, Space.VanishY, ex, ey, rail);
            for (var k = 0; k < 4; k++)
            {
                var u = (k * 0.25f + frame * 0.015f) % 1;
                u *= u;
                d.SetPixel((int)(Space.VanishX + (ex - Space.VanishX) * u), (int)(Space.VanishY + (ey - Space.VanishY) * u), Dim(Orchid, 0.25f + 0.5f * u));
            }
        }
        foreach (var g in gates)
        {
            var (fy, s) = Perspective(g.Y);
            int y = (int)fy;
            int left = (int)MathF.Round(32 + (g.Center - g.HalfWidth - 32) * s);
            int right = (int)MathF.Round(32 + (g.Center + g.HalfWidth - 32) * s);
            int lo = (int)MathF.Round(32 - 32 * s), hi = (int)MathF.Round(32 + 32 * s);
            var near = Math.Clamp((g.Y - 8) / 27, 0, 1);
            var rim = Dim(g.Passed ? Steel : g.Exit ? Ice : Orchid, 0.3f + 0.7f * near);
            var post = Math.Max(1, (int)MathF.Round(2 * s));
            if (left > lo) d.DrawLine(lo, y, left, y, rim);
            if (hi > right) d.DrawLine(right, y, hi, y, rim);
            d.DrawLine(left, y - post, left, y, rim);
            d.DrawLine(right, y - post, right, y, rim);
            if (!g.Passed && near >= 1)
            {
                // Close gates throw light on the floor below them.
                var under = Dim(rim, 0.25f);
                for (var x = Math.Max(0, lo); x < left; x += 2) d.SetPixel(x, y + 1, under);
                for (var x = right + 1; x <= Math.Min(63, hi); x += 2) d.SetPixel(x, y + 1, under);
            }
            var tip = Dim(Color.White, 0.3f + 0.7f * near);
            d.SetPixel(left + 1, y, tip);
            d.SetPixel(right - 1, y, tip);
        }
    }

    private static void Disc(IDisplay d, float cx, float cy, float radius, Color color, float strength)
    {
        var r = (int)MathF.Ceiling(radius);
        for (var y = -r; y <= r; y++)
        for (var x = -r; x <= r; x++)
        {
            var dist = MathF.Sqrt(x * x + y * y);
            if (dist > radius) continue;
            var k = strength * (1 - dist / radius) * (1 - dist / radius);
            if (k < 0.05f) continue;
            int px = (int)MathF.Round(cx) + x, py = (int)MathF.Round(cy) + y;
            if (px is < 0 or > 63 || py is < 7 or > 56) continue;
            d.SetPixel(px, py, Dim(color, k));
        }
    }

    private static Color Dim(Color c, float k)
    {
        k = Math.Clamp(k, 0, 1);
        return Color.FromArgb((int)(c.R * k), (int)(c.G * k), (int)(c.B * k));
    }

    private static Color Blend(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }
}
