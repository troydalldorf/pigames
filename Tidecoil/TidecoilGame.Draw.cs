using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Tidecoil.Bits;

namespace Tidecoil;

public partial class TidecoilGame
{
    /// <summary>Five colours that stay apart on the LEDs: red, yellow, green, cyan, magenta.</summary>
    public static readonly Color[] Pearls =
    {
        Color.FromArgb(255, 42, 36), Color.FromArgb(255, 196, 0), Color.FromArgb(30, 255, 80),
        Color.FromArgb(20, 200, 255), Color.FromArgb(255, 50, 200),
    };

    private static readonly Color Foam = Color.FromArgb(120, 255, 230);
    private static readonly Color Groove = Color.FromArgb(0, 12, 13);
    private static readonly Color Hull = Color.FromArgb(40, 120, 128);
    private static readonly Color Dome = Color.FromArgb(90, 200, 200);
    private static readonly Color Rail = Color.FromArgb(6, 26, 28);
    private static readonly Color Hud = Color.FromArgb(90, 160, 150);
    private static readonly Color Gold = Color.FromArgb(255, 220, 110);
    private static readonly Color MawRed = Color.FromArgb(255, 30, 20);
    private static readonly Color MawCalm = Color.FromArgb(40, 200, 180);

    private readonly Fireworks fireworks;
    private readonly List<Spark> sparks = new();
    private readonly List<Ripple> ripples = new();
    private readonly List<Float> floats = new();
    private readonly int[] spoutFlash = new int[2];
    private readonly float[] glow = new float[64 * 64 * 3];

    private sealed class Spark { public float X, Y, Vx, Vy; public int Life, Max; public Color Color; }
    private sealed class Ripple { public float X, Y, R, Grow; public int Life, Max; public Color Color; }
    private sealed class Float { public string Text = ""; public float X, Y; public int Life, Owner; public Color Color; }

    // ---------- Effects ----------

    private static Color PearlColor(int c) => c < 0 ? Color.White : Pearls[c % Pearls.Length];

    private void OnEvent(BoardFx e)
    {
        switch (e.Kind)
        {
            case BoardEvent.Burst:
                var c = PearlColor(e.Color);
                for (var i = 0; i < 5; i++) AddSpark(e.X, e.Y, 0.25f + (float)random.NextDouble() * 0.6f, c, 18 + random.Next(10));
                ripples.Add(new Ripple { X = e.X, Y = e.Y, R = 1, Grow = 0.6f, Life = 10, Max = 10, Color = c });
                break;
            case BoardEvent.Combo:
                Say($"X{e.Value}", e.X, e.Y - 6, PearlColor(e.Color), e.Owner);
                shake = Math.Max(shake, e.Value >= 3 ? 4 : 2);
                break;
            case BoardEvent.Thread:
                Say("+50", e.X, e.Y - 6, Foam, e.Owner);
                ripples.Add(new Ripple { X = e.X, Y = e.Y, R = 1, Grow = 0.8f, Life = 12, Max = 12, Color = Color.White });
                break;
            case BoardEvent.Power:
                var power = (Power)e.Color;
                Say(power switch { Power.Ebb => "EBB", Power.Flare => "FLARE", _ => "PRISM" }, e.X, e.Y - 7, power == Power.Ebb ? Foam : Color.White, e.Owner);
                if (power == Power.Flare)
                {
                    ripples.Add(new Ripple { X = e.X, Y = e.Y, R = 2, Grow = 0.9f, Life = 16, Max = 16, Color = Color.White });
                    shake = Math.Max(shake, 5);
                }
                break;
            case BoardEvent.Fire:
                AddSpark(e.X, e.Y, 0.3f, PearlColor(e.Color), 6);
                break;
            case BoardEvent.Surge:
                spoutFlash[1 - e.Owner] = 20;
                break;
            case BoardEvent.Swallow:
                ripples.Add(new Ripple { X = e.X, Y = e.Y, R = 2, Grow = 0.7f, Life = 24, Max = 24, Color = MawRed });
                break;
        }
    }

    private void AddSpark(float x, float y, float speed, Color color, int life)
    {
        var a = random.NextDouble() * Math.PI * 2;
        sparks.Add(new Spark { X = x, Y = y, Vx = (float)Math.Cos(a) * speed, Vy = (float)Math.Sin(a) * speed, Life = life, Max = life, Color = color });
    }

    /// <summary>Floating words. In the duel, player 2's face their seat.</summary>
    private void Say(string text, float x, float y, Color color, int owner) =>
        floats.Add(new Float { Text = text, X = x, Y = y, Life = 45, Color = color, Owner = Duel ? owner : 0 });

    private void Celebrate(float x, float y)
    {
        var shells = new[] { FireworkShell.Peony, FireworkShell.Pistil, FireworkShell.Chrysanthemum, FireworkShell.Ring };
        fireworks.Burst(shells[random.Next(shells.Length)], x, y, Pearls[random.Next(Pearls.Length)], Pearls[random.Next(Pearls.Length)], 0.45f);
    }

    private void StepFx()
    {
        fireworks.Update();
        for (var i = sparks.Count - 1; i >= 0; i--)
        {
            var s = sparks[i];
            s.X += s.Vx;
            s.Y += s.Vy;
            s.Vx *= 0.95f;
            s.Vy *= 0.95f;
            if (--s.Life <= 0) sparks.RemoveAt(i);
        }
        for (var i = ripples.Count - 1; i >= 0; i--)
        {
            var r = ripples[i];
            r.R += r.Grow;
            if (--r.Life <= 0) ripples.RemoveAt(i);
        }
        for (var i = floats.Count - 1; i >= 0; i--)
        {
            var f = floats[i];
            f.Y += f.Owner == 1 ? 0.08f : -0.08f;
            if (--f.Life <= 0) floats.RemoveAt(i);
        }
        for (var i = 0; i < 2; i++)
            if (spoutFlash[i] > 0)
                spoutFlash[i]--;
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        Array.Clear(glow);
        DrawSea();
        foreach (var c in Board.Chains) DrawChannel(c);
        if (Duel) DrawSpout();
        foreach (var c in Board.Chains) DrawPearls(c);
        foreach (var s in Board.Shots)
        {
            var color = PearlColor(s.Color);
            Disc(s.X, s.Y, 1.25f, color, 1);
            Add(s.X, s.Y - s.Vy, color, 0.25f);
        }
        foreach (var b in Board.Bells) DrawBell(b);
        foreach (var s in sparks) Add(s.X, s.Y, s.Color, (float)s.Life / 28);
        foreach (var r in ripples) Circle(r.X, r.Y, r.R, r.Color, (float)r.Life / (r.Max * 2.2f));

        var dx = shake > 0 ? random.Next(-1, 2) : 0;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var sx = x - dx;
            if (sx is < 0 or > 63) continue;
            var i = (y * 64 + sx) * 3;
            display.SetPixel(x, y, Color.FromArgb((int)Math.Min(255, glow[i]), (int)Math.Min(255, glow[i + 1]), (int)Math.Min(255, glow[i + 2])));
        }
        fireworks.Draw(display);
        DrawWords(display);
    }

    private void DrawSea()
    {
        // A faint shimmer so the sea isn't dead black, kept very dim: the panel shares its supply.
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var v = 2.2f + 1.6f * MathF.Sin(x * 0.28f + tick * 0.02f + MathF.Sin(y * 0.21f + tick * 0.013f) * 2);
            var i = (y * 64 + x) * 3;
            glow[i + 1] += 1.5f + v * 0.5f;
            glow[i + 2] += 3 + v;
        }
        // Rails.
        for (var x = 3; x < 61; x++)
        {
            Add(x, 63, Rail, 1);
            if (Duel) Add(x, 0, Rail, 1);
        }
    }

    private void DrawChannel(Chain c)
    {
        var t = c.Track;
        for (var s = 0f; s < t.Length; s += 1.5f)
        {
            var (x, y) = t.At(s);
            Add(x, y, Groove, 1);
        }
        // The Maw: teal when calm, pulsing faster and redder as the head comes close.
        var (ex, ey) = t.End;
        var d = Math.Clamp((c.Danger - 0.45f) / 0.55f, 0, 1);
        var pulse = 0.5f + 0.5f * MathF.Sin(tick * 0.08f * (1 + d * 4));
        var color = Mix(MawCalm, MawRed, d);
        Circle(ex, ey, 3, color, 0.35f + 0.65f * d * pulse);
        Circle(ex, ey, 2, color, 0.08f + 0.2f * d);
    }

    private void DrawSpout()
    {
        var k = 0.5f + 0.3f * MathF.Sin(tick * 0.1f);
        Disc(32, 32, 1.6f, Foam, k * 0.8f);
        for (var i = 0; i < 2; i++)
            if (spoutFlash[i] > 0)
            {
                // Flash where this player's chain comes out, as the surge goes in.
                var (sx, sy) = Board.Chains[i].Track.At(0);
                Circle(sx, sy, 2 + (20 - spoutFlash[i]) * 0.3f, Pearls[0], spoutFlash[i] / 30f);
            }
    }

    private void DrawPearls(Chain c)
    {
        foreach (var p in c.Pearls)
        {
            if (p.S < 0) continue;
            var (x, y) = c.Track.At(p.S);
            if (p.Settle > 0)
            {
                x += (p.FromX - x) * p.Settle;
                y += (p.FromY - y) * p.Settle;
            }
            Disc(x, y, 1.55f, Pearls[p.Color], 0.95f);
            Add(x - 0.6f, y - 0.6f, Color.FromArgb(60, 60, 60), 1);
            if (p.Power != Power.None && tick / 8 % 2 == 0) Add(x, y, Color.FromArgb(200, 200, 200), 1);
        }
    }

    private void DrawBell(Bell b)
    {
        int Row(int k) => b.Id == 0 ? 63 - k : k;
        var x = (int)MathF.Floor(b.X);
        for (var i = -2; i <= 2; i++) Add(x + i, Row(1), Hull, 1);
        for (var i = -1; i <= 1; i++) Add(x + i, Row(2), Dome, 1);
        var loaded = b.Prism ? Mix(Pearls[tick / 8 % Pearls.Length], Color.White, 0.6f) : Pearls[b.Current];
        Disc(b.X, b.Id == 0 ? 59.5f : 4.5f, 1.3f, loaded, 1);
        Add(x + (b.Id == 0 ? 4 : -4), Row(1), Pearls[b.Next], 0.45f);

        if (phase != Phase.Play) return;
        // The aim line: marching dots in the loaded colour, up to the pearl it would meet.
        var hit = Board.FirstHit(b.X, b.MuzzleY, b.Dir);
        float stop = b.Dir < 0 ? -1 : 64;
        if (hit != null) stop = hit.Value.Chain.Track.At(hit.Value.Chain.Pearls[hit.Value.Index].S).Y - b.Dir * 2;
        for (var y = b.MuzzleY + b.Dir * 2; b.Dir < 0 ? y > stop : y < stop; y += b.Dir)
            if (((int)(y + tick / 3f) % 3 + 3) % 3 == 0)
                Add(b.X, y, loaded, 0.2f);
    }

    private void DrawWords(IDisplay display)
    {
        var p2 = new RotatedDisplay(display);
        foreach (var f in floats)
        {
            var k = Math.Min(1, f.Life / 20f);
            var color = Dim(f.Color, k);
            var w = TinyFont.Width(f.Text);
            var x = (int)Math.Clamp(f.X - w / 2f, 0, 64 - w);
            var y = (int)Math.Clamp(f.Y, 0, 58);
            if (f.Owner == 1) TinyFont.Draw(p2, 63 - x - w + 1, 63 - y - 4, color, f.Text);
            else TinyFont.Draw(display, x, y, color, f.Text);
        }

        if (!Duel)
        {
            var score = Score.ToString();
            TinyFont.Draw(display, 64 - TinyFont.Width(score), 0, Hud, score);
            for (var i = 0; i < lives; i++)
            {
                display.SetPixel(1 + i * 3, 1, Pearls[3]);
                display.SetPixel(2 + i * 3, 1, Pearls[3]);
            }
            if (banner > 0) TinyFont.DrawCentered(display, 32, 51, Dim(phase == Phase.Sinking ? Pearls[0] : Foam, Math.Min(1, banner / 25f)), bannerText);
            return;
        }

        // Round pips beside each rail, and the banner and result facing both seats.
        for (var i = 0; i < 2; i++)
        {
            var seat = i == 0 ? display : p2;
            for (var r = 0; r < 2; r++) seat.SetPixel(62, 61 - r * 3, r < wins[i] ? Gold : Rail);
        }
        if (banner > 0 && phase == Phase.Play)
        {
            var k = Math.Min(1, banner / 25f);
            TinyFont.DrawCentered(display, 32, 40, Dim(Foam, k), bannerText);
            TinyFont.DrawCentered(p2, 32, 40, Dim(Foam, k), bannerText);
        }
        if (phase == Phase.RoundOver && roundWinner >= 0)
        {
            TinyFont.DrawCentered(roundWinner == 0 ? display : p2, 32, 40, Gold, "WIN");
        }
    }

    // ---------- The glow buffer ----------

    private void Add(float x, float y, Color c, float k)
    {
        var px = (int)MathF.Floor(x);
        var py = (int)MathF.Floor(y);
        if (px is < 0 or > 63 || py is < 0 or > 63) return;
        var i = (py * 64 + px) * 3;
        glow[i] += c.R * k;
        glow[i + 1] += c.G * k;
        glow[i + 2] += c.B * k;
    }

    /// <summary>A soft disc, each pixel lit by how much of it the circle covers.</summary>
    private void Disc(float x, float y, float r, Color c, float k)
    {
        for (var py = (int)MathF.Floor(y - r - 1); py <= y + r + 1; py++)
        for (var px = (int)MathF.Floor(x - r - 1); px <= x + r + 1; px++)
        {
            var d = MathF.Sqrt((px + 0.5f - x) * (px + 0.5f - x) + (py + 0.5f - y) * (py + 0.5f - y));
            var f = Math.Clamp(r + 0.5f - d, 0, 1) * k;
            if (f > 0) Add(px, py, c, f);
        }
    }

    private void Circle(float x, float y, float r, Color c, float k)
    {
        var n = Math.Max(8, (int)MathF.Ceiling(r * 6.3f));
        for (var i = 0; i < n; i++)
        {
            var a = i * MathF.PI * 2 / n;
            Add(x + r * MathF.Cos(a), y + r * MathF.Sin(a), c, k);
        }
    }

    private static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    private static Color Dim(Color c, float k)
    {
        k = Math.Clamp(k, 0, 1);
        return Color.FromArgb((int)(c.R * k), (int)(c.G * k), (int)(c.B * k));
    }
}
