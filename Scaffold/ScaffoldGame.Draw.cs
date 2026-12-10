using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace Scaffold;

public sealed partial class ScaffoldGame
{
    // A night building site: steel-blue beams, orange scaffold ladders, a yellow wrecking crane on top.
    private static readonly Color Steel = Color.FromArgb(128, 150, 176);
    private static readonly Color Brace = Color.FromArgb(46, 54, 70);
    private static readonly Color Rail = Color.FromArgb(255, 140, 36);
    private static readonly Color Select = Color.FromArgb(62, 214, 230);
    private static readonly Color Gold = Color.FromArgb(255, 192, 67);
    private static readonly Color Cable = Color.FromArgb(184, 104, 52);
    private static readonly Color[] Ink =
    {
        Color.Transparent, Color.FromArgb(40, 44, 52), Color.FromArgb(232, 170, 120),
        Color.FromArgb(30, 62, 86), Color.Ivory, Color.FromArgb(255, 112, 20),
        Color.FromArgb(52, 74, 128), Color.FromArgb(40, 224, 180), Gold, Color.FromArgb(250, 212, 40)
    };
    // The wrecker: a tracked crane cab with a lit window, claws and hazard stripes.
    private static readonly string[] Wrecker =
    {
        "...99999...", "..9333339..", "..9343439..", "..9999999..", "88.99599.88",
        ".899999998.", "..9595959..", "..9999999..", ".111111111.", "1.1.1.1.1.1"
    };
    // The steeplejack: yellow hard hat, hi-vis vest, navy work trousers.
    private static readonly string[] Jack = { ".999.", "99999", ".224.", "25552", ".666.", ".1.1." };
    private static readonly string[] Stride = { ".999.", "99999", ".224.", "2555.", ".666.", "11..1" };
    private static readonly string[] Climb = { ".999.", ".999.", "2552.", ".5552", ".666.", ".1.1." };
    private static readonly string[] Flag = { "1777.", "17777", "1777.", "1....", "1....", "11..." };
    private static readonly string[] SparkArt = { "4.8.4", ".848.", "84448", ".848.", "4.8.4" };

    public void Draw(IDisplay display)
    {
        foreach (var ladder in Ladders)
        {
            var top = Girders[ladder.Row + 1].Surface(ladder.X);
            var bottom = Girders[ladder.Row].Surface(ladder.X) - 1;
            display.DrawLine(ladder.X - 2, top, ladder.X - 2, bottom, Rail);
            display.DrawLine(ladder.X + 2, top, ladder.X + 2, bottom, Rail);
            for (int rung = top + 2; rung < bottom; rung += 3)
                display.DrawLine(ladder.X - 1, rung, ladder.X + 1, rung, Rail);
        }
        for (int floor = 0; floor < Girders.Length; floor++)
        {
            var beam = Girders[floor];
            for (int px = beam.Left; px <= beam.Right; px++)
            {
                int bolt = Rivets ? RivetAt(px, floor) : -1;
                if (bolt >= 0 && (removed & (1 << bolt)) != 0) continue;
                int py = beam.Surface(px);
                display.SetPixel(px, py, bolt >= 0 ? Gold : Steel);
                display.SetPixel(px, py + (px % 4 == 0 ? 1 : 2), Brace);
                if (bolt >= 0) display.SetPixel(px, py - 1, Gold);
            }
        }

        int craneAt = Rivets ? 32 : (int)craneX;
        int craneSoles = Girders[3].Surface(craneAt) - 1;
        if (Rivets && phase == Phase.Cleared) craneSoles += (54 - countdown) / 2;
        Stamp(display, Wrecker, craneAt, craneSoles);
        if (!Rivets)
        {
            Stamp(display, Flag, 51, Girders[4].Top - 1);
            if (throwIn <= 12 && phase == Phase.Playing)
                DrawSpool(display, craneAt + 6, craneSoles - 3, false);
        }
        var target = versus ? DropTarget().Spool : null;
        foreach (var b in spools)
            DrawSpool(display, (int)MathF.Round(b.X), (int)MathF.Round(b.Y), b == target);
        foreach (var spark in sparks)
            Stamp(display, SparkArt, (int)spark.X, Girders[spark.Row].Top - 1, tick / 5 % 2 == 0);

        if (phase != Phase.Hit || countdown / 3 % 2 == 0)
        {
            var sprite = climbing != null ? Climb : airborne || walkFrame / 5 % 2 == 1 ? Stride : Jack;
            Stamp(display, sprite, (int)MathF.Round(x), (int)MathF.Round(y),
                climbing != null ? walkFrame / 5 % 2 == 1 : facing < 0);
        }

        for (int i = 0; i < lives; i++)
        {
            int hx = 1 + i * 5;
            display.DrawLine(hx + 1, 1, hx + 2, 1, Ink[9]);
            display.DrawLine(hx, 2, hx + 3, 2, Ink[9]);
            display.DrawLine(hx + 1, 3, hx + 2, 3, Ink[2]);
        }
        if (versus)
        {
            var otherSeat = new RotatedDisplay(display);
            TinyFont.Draw(otherSeat, 1, 59, throwIn == 0 ? Color.LimeGreen : Brace, "ROLL");
            TinyFont.Draw(otherSeat, 20, 59, target != null ? Select : Brace, "DROP");
        }
        else
        {
            var digits = score.ToString();
            TinyFont.Draw(display, 63 - TinyFont.Width(digits), 0, Color.Ivory, digits);
        }

        if (phase == Phase.Ready && versus)
        {
            Banner(new RotatedDisplay(display), 35, "CRANE", "ROLL G  DROP B", Gold);
            Banner(display, 34, "CLIMBER", "CLIMB   JUMP G", Ink[5]);
        }
        else if (phase == Phase.Ready)
            Banner(display, 25, Rivets ? "BOLTS" : "SPOOLS", Rivets ? "PULL 8 BOLTS" : "REACH THE FLAG", Gold);
        else if (phase == Phase.Cleared)
            Banner(display, 27, Rivets ? "CRANE DOWN!" : "TOPPED OUT!", versus ? "CLIMBER WINS" : "+ BONUS", Gold);
        else if (phase == Phase.Hit && lives == 0 && versus)
            Banner(new RotatedDisplay(display), 27, "CRANE WINS!", "CLIMBER OUT", Gold);
    }

    private static void Banner(IDisplay d, int top, string title, string prompt, Color accent)
    {
        d.DrawRectangle(1, top - 2, 62, 17, Brace, Color.Black);
        TinyFont.DrawCentered(d, 32, top, accent, title);
        TinyFont.DrawCentered(d, 32, top + 7, Color.Ivory, prompt);
    }

    // A cable drum on its side: amber flanges either end, copper cable wound between them.
    private void DrawSpool(IDisplay d, int cx, int soles, bool selected)
    {
        var rim = selected ? Select : Gold;
        for (int dx = -2; dx <= 2; dx++)
        for (int dy = -3; dy <= 0; dy++)
        {
            int px = cx + dx;
            if (px < 0 || px >= d.Width) continue;
            bool flange = Math.Abs(dx) == 2;
            bool turn = (dy + tick / 4) % 2 == 0;
            d.SetPixel(px, soles + dy, flange ? rim : turn ? Cable : Ink[1]);
        }
    }

    private static void Stamp(IDisplay d, string[] art, int cx, int soles, bool flip = false)
    {
        int width = art[0].Length;
        for (int j = 0; j < art.Length; j++)
        for (int i = 0; i < width; i++)
        {
            char pixel = art[j][i];
            if (pixel == '.') continue;
            int px = cx - width / 2 + (flip ? width - 1 - i : i);
            int py = soles - art.Length + 1 + j;
            if (px >= 0 && px < d.Width && py >= 0 && py < d.Height)
                d.SetPixel(px, py, Ink[pixel - '0']);
        }
    }
}
