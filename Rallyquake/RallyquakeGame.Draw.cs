using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Rallyquake.Bits;

namespace Rallyquake;

/// <summary>Effects and drawing.</summary>
public partial class RallyquakeGame
{
    private static readonly Color BottomColor = Color.FromArgb(47, 184, 255);
    private static readonly Color TopColor = Color.FromArgb(255, 61, 154);
    private static readonly Color Purple = Color.FromArgb(170, 80, 255);
    private static readonly Color Yellow = Color.FromArgb(255, 210, 31);
    private static readonly Color QuakeRed = Color.FromArgb(255, 50, 40);
    private static readonly Color CourtLine = Color.FromArgb(32, 32, 44);
    private static readonly Color WindBlue = Color.FromArgb(120, 170, 255);
    private static readonly Color PipEmpty = Color.FromArgb(40, 28, 0);

    private readonly Particles sparks = new(gravity: 0.03f, maxParticles: 500);
    private readonly Afterimage dashMarks = new(0.6f);
    private readonly FloatingText labels = new();
    private readonly List<Ring> rings = new();
    private readonly ScreenShake shake = new();
    private string bannerText = "";
    private int bannerLeft;

    private static Color ColorOf(int player) => player == 0 ? BottomColor : TopColor;

    private void TickEffects()
    {
        sparks.Update();
        dashMarks.Update();
        if (tick % 2 == 0) labels.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        shake.Update();
        if (bannerLeft > 0) bannerLeft--;
        for (var i = 0; i < bumpers.Count; i++)
            if (bumpers[i].Flash > 0) bumpers[i] = (bumpers[i].X, bumpers[i].Y, bumpers[i].Flash - 1);
    }

    private float Rand(float min, float max) => min + (float)random.NextDouble() * (max - min);

    private void Sparks(float x, float y, Color color, int count, float speed = 1)
    {
        for (var i = 0; i < count; i++)
        {
            var a = Rand(0, MathF.Tau);
            var v = Rand(0.2f, 1) * speed;
            sparks.Add(x, y, MathF.Cos(a) * v, MathF.Sin(a) * v, color, (int)Rand(15, 35));
        }
    }

    private void Say(string text, Paddle p, Color color, int life = 40) =>
        labels.Add(text, p.X, p.Id == 1 ? 8 : 50, color, life);

    private void WallSpark(Ball b, int x) => Sparks(x, b.Y + 1, Court.HeatColor(b.Heat), 3, 0.5f);

    private void Dashed(Paddle p, float from)
    {
        var color = ColorFx.Dim(ColorOf(p.Id), 0.5f);
        var steps = (int)Math.Abs(p.X - from) / 3;
        for (var i = 0; i < steps; i++)
        {
            var x = from + (p.X - from) * i / Math.Max(1, steps);
            dashMarks.Add((int)MathF.Round(x - p.Width / 2f), p.Row, p.Width, 2, color, 8 + i * 3);
        }
    }

    private void Quaked(Paddle p)
    {
        shake.Start(20, 1);
        Say("QUAKE", p, QuakeRed);
    }

    private void Hit(Ball b, Paddle p, bool smash)
    {
        Sparks(b.X + 1, p.Id == 1 ? 3 : 60, ColorOf(p.Id), 8);
        if (!smash) return;
        rings.Add(new Ring(b.X + 1, p.Row + 1, 0.9f, 15) { Color = Color.White, AltColor = Court.Heat[0] });
        shake.Start(8, 1);
        Say("SMASH", p, Color.White, 35);
    }

    private void Nova(Ball b)
    {
        rings.Add(new Ring(b.X + 1, b.Y + 1, 0.9f, 20) { Color = Color.White, AltColor = Court.Heat[7] });
        labels.Add("NOVA!", 32, 29, Color.White, 40);
    }

    private void Scored(Ball b, int scorer)
    {
        var x = Math.Clamp(b.X + 1, 2, 61);
        var goalY = scorer == 1 ? 63 : 0;
        // A blast on the goal line: a white core and a fan of embers thrown back into the court.
        for (var i = 0; i < 24; i++)
            sparks.Add(x + Rand(-2, 2), goalY, Rand(-1.4f, 1.4f), (scorer == 1 ? -1 : 1) * Rand(0.3f, 1.8f), i % 3 == 0 ? Color.White : ColorOf(scorer), (int)Rand(25, 50));
        for (var k = 0; k < 3; k++) Sparks(x, goalY, k == 0 ? Color.White : Court.HeatColor(b.Heat), 14, 1.6f);
        rings.Add(new Ring(x, goalY, 0.9f, 18) { Color = ColorOf(scorer), AltColor = Color.White });
        shake.Start(14, 2);
    }

    private void Announce(CourtEvent e)
    {
        bannerText = e switch
        {
            CourtEvent.BlackHole => "BLACK HOLE",
            CourtEvent.Multiball => "MULTIBALL",
            _ => e.ToString().ToUpperInvariant(),
        };
        bannerLeft = 90;
    }

    // After the match the loser's half crumbles, row by row from their goal toward the centre.
    private void Dissolve()
    {
        if (overTicks > 64 || overTicks % 2 != 0) return;
        var row = overTicks / 2;
        var y = winner == 0 ? row : 63 - row;
        for (var x = 0; x < 64; x += 2)
            sparks.Add(x + Rand(0, 2), y, Rand(-0.3f, 0.3f), winner == 0 ? Rand(0, 0.4f) : Rand(-0.4f, 0), ColorOf(1 - winner), (int)Rand(20, 40));
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        var view = new OffsetDisplay(display);
        shake.Apply(view);
        DrawCourt(view);
        dashMarks.Draw(view);
        foreach (var p in paddles) DrawPaddle(view, p);
        foreach (var b in balls) DrawBall(view, b);
        if (serveLeft > 0 && winner < 0 && tick % 20 < 10) view.DrawRectangle(31, 31, 2, 2, Color.White, Color.White);
        sparks.Draw(view);
        foreach (var r in rings) r.Draw(view);
        labels.Draw(view);
        DrawBanners(display);
    }

    private void DrawCourt(IDisplay view)
    {
        if (Event == CourtEvent.BlackHole)
        {
            for (var k = 0; k < 40; k++)
            {
                var a = k * 2.4f + tick * 0.03f;
                var r = (k * 7 + tick * 0.25f) % 30 + 2;
                view.SetPixel((int)(32 + MathF.Cos(a) * r), (int)(32 + MathF.Sin(a) * r), ColorFx.Dim(Purple, 0.15f + 0.35f * (1 - r / 32)));
            }
            var pr = 3 + MathF.Sin(tick * 0.2f);
            for (var a = 0f; a < MathF.Tau; a += 0.3f)
                view.SetPixel((int)MathF.Round(32 + MathF.Cos(a) * pr), (int)MathF.Round(32 + MathF.Sin(a) * pr), ColorFx.Dim(Purple, 0.8f));
        }
        if (Event == CourtEvent.Wind)
        {
            for (var x = 0; x < 64; x += 8)
            {
                var drift = (int)(x + tick * 0.5f) % 64;
                view.SetPixel(drift, 18, ColorFx.Dim(WindBlue, 0.35f));
                view.SetPixel((drift + 1) % 64, 19, ColorFx.Dim(WindBlue, 0.2f));
                view.SetPixel(63 - drift, 45, ColorFx.Dim(WindBlue, 0.35f));
                view.SetPixel(63 - (drift + 1) % 64, 44, ColorFx.Dim(WindBlue, 0.2f));
            }
        }

        // The centre line turns red in a quake and slides toward the victim.
        var slide = quakeLeft > 0 ? (quakeOwner == 1 ? 1 : -1) * Math.Min(6, (QuakeTicks - quakeLeft) / 6) : 0;
        var line = quakeLeft > 0 ? ColorFx.Pulse(QuakeRed, ColorFx.Dim(QuakeRed, 0.5f), tick, 4) : CourtLine;
        for (var x = 0; x < 64; x += 4)
        {
            view.SetPixel(x, 31 + slide, line);
            view.SetPixel(x + 1, 31 + slide, line);
        }

        foreach (var (bx, by, flash) in bumpers)
            for (var a = 0f; a < MathF.Tau; a += 0.25f)
                view.SetPixel((int)MathF.Round(bx + MathF.Cos(a) * 3), (int)MathF.Round(by + MathF.Sin(a) * 3), flash > 0 ? Color.White : ColorFx.Dim(Yellow, 0.7f));

        // Scores sit dim in each half, the top one turned round for the player at that end.
        var lead = winner >= 0 && tick % 30 < 15;
        TinyFont.Draw(view, 2, 35, lead && winner == 0 ? BottomColor : ColorFx.Dim(BottomColor, 0.45f), score[0].ToString());
        TinyFont.Draw(new RotatedDisplay(view), 2, 35, lead && winner == 1 ? TopColor : ColorFx.Dim(TopColor, 0.45f), score[1].ToString());
    }

    private void DrawPaddle(IDisplay view, Paddle p)
    {
        var color = ColorOf(p.Id);
        if (p.ArmTicks > 0) color = Color.White;
        if (p.GhostLoaded && tick % 10 < 5) color = Purple;
        if (p.WhiffTicks > 0) color = ColorFx.Dim(color, 0.3f);
        var left = (int)MathF.Round(p.Left);
        view.DrawRectangle(left, p.Row, p.Width, 1, color, color);
        var under = ColorFx.Dim(color, 0.75f);
        view.DrawRectangle(left, p.Row + 1, p.Width, 1, under, under);

        // Charge pips on the edge behind the paddle, in the player's right-hand corner.
        var y = p.Id == 0 ? 63 : 0;
        for (var k = 0; k < Court.MaxMeter; k++)
            view.SetPixel(p.Id == 0 ? 62 - k * 2 : 1 + k * 2, y, k < p.Meter ? Yellow : PipEmpty);
    }

    private void DrawBall(IDisplay view, Ball b)
    {
        if (b.Hidden(tick)) return;
        var color = Court.HeatColor(b.Heat);
        for (var k = 0; k < b.Trail.Count; k++)
        {
            var fade = 1 - (float)k / b.Trail.Count;
            var (tx, ty) = b.Trail[k];
            view.SetPixel((int)MathF.Round(tx), (int)MathF.Round(ty), ColorFx.Dim(color, 0.45f * fade));
            view.SetPixel((int)MathF.Round(tx) + 1, (int)MathF.Round(ty) + 1, ColorFx.Dim(color, 0.25f * fade));
        }
        view.DrawRectangle((int)MathF.Round(b.X), (int)MathF.Round(b.Y), 2, 2, color, color);
    }

    // Banners don't shake. Each player reads the result from their own end.
    private void DrawBanners(IDisplay display)
    {
        if (bannerLeft > 0 && winner < 0)
            Band(display, 29, bannerText, tick % 20 < 12 ? Color.White : Yellow);
        if (winner < 0 || overTicks < 30) return;
        var blink = tick % 30 < 20;
        if (mode == RallyquakeMode.Solo)
        {
            Band(display, 44, winner == 0 ? "YOU WIN" : "BOT WINS", blink ? ColorOf(winner) : Color.White);
            return;
        }
        Band(display, 44, winner == 0 ? "YOU WIN" : "YOU LOSE", blink ? ColorOf(winner) : Color.White);
        Band(new RotatedDisplay(display), 44, winner == 1 ? "YOU WIN" : "YOU LOSE", blink ? ColorOf(winner) : Color.White);
    }

    private static void Band(IDisplay display, int y, string text, Color color)
    {
        display.DrawRectangle(0, y - 2, 64, 9, Color.Black, Color.Black);
        TinyFont.DrawCentered(display, 32, y, color, text);
    }
}
