using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace LaserLab;

public sealed partial class LaserLabGame
{
    private readonly Canvas frame = new();
    private static readonly Color Ruby = Color.FromArgb(255, 43, 101);
    private static readonly Color Aqua = Color.FromArgb(23, 210, 255);
    private static readonly Color Gold = Color.FromArgb(255, 185, 68);
    private static readonly Color Glass = Color.FromArgb(170, 205, 239);
    private static readonly Color Active = Color.FromArgb(107, 248, 141);
    private static readonly Color Steel = Color.FromArgb(33, 61, 76);
    private static readonly Color Ink = Color.FromArgb(5, 10, 19);
    private static readonly Color P1 = Color.FromArgb(165, 255, 193);
    private static readonly Color P2 = Gold;

    private static Color BeamColor(Band b) => b == Band.Ruby ? Ruby : Aqua;
    private static (int X, int Y) Centre(Cell c) => (7 + c.X * 8, 13 + c.Y * 8);
    private Color Theme => levelIndex < 4 ? Color.FromArgb(66, 125, 177) :
        levelIndex < 7 ? Color.FromArgb(133, 91, 179) :
        levelIndex < 11 ? Color.FromArgb(34, 161, 164) : Gold;

    public void Draw(IDisplay display)
    {
        frame.Clear();
        if (Phase == LabPhase.Briefing) DrawBriefing();
        else
        {
            DrawBench();
            DrawHud();
            if (Phase == LabPhase.Powered && PhaseSteps > 22) DrawClear();
            if (Phase == LabPhase.Finished) DrawFinish();
        }
        frame.Blit(display);
    }

    private void DrawBench()
    {
        // Midnight anodized metal, shallow machine grooves and small status lamps. Keeping the
        // backdrop dim leaves plenty of contrast and power headroom for the real laser light.
        frame.Fill(0, 0, 64, 64, Ink);
        frame.Frame(2, 8, 60, 50, Theme, .34f);
        frame.Frame(3, 9, 58, 48, Steel, .55f);
        for (var i = 0; i < LabLevel.Width * LabLevel.Height; i++)
        {
            var c = Cell.At(i);
            var (x, y) = Centre(c);
            frame.Fill(x - 3, y - 3, 7, 7, Theme, (i + c.Y) % 2 == 0 ? .055f : .035f);
            frame.Set(x - 3, y - 3, Theme, .26f);
            frame.Set(x + 3, y + 3, Theme, .16f);
            frame.Set(x, y, Steel, .37f);
            DrawBase(c, Level.TileAt(i, mask));
        }
        for (var y = 11; y < 56; y += 4)
        {
            var k = .12f + .3f * Pulse(y * .45f - step * .11f);
            frame.Set(1, y, Theme, k);
            frame.Set(62, 66 - y, Theme, k);
        }

        // Dim afterglow of the old optical path, then additive new beams with colored corona,
        // hot core, and travelling energy packets. All rays are drawn at exact native pixels.
        var age = step - changedAt;
        if (age < 7)
            foreach (var ray in previousRays) DrawRay(ray, .15f * (1 - age / 7f), false);
        foreach (var ray in trace.Rays) DrawRay(ray, 1, true);
        foreach (var impact in trace.Impacts)
        {
            var (x, y) = Centre(impact.At);
            if (impact.Correct) continue;
            var col = BeamColor(impact.Band);
            for (var j = 0; j < 3; j++)
            {
                var a = step * .24f + j * MathF.Tau / 3;
                frame.Add(x + (int)MathF.Round(MathF.Cos(a) * 3), y + (int)MathF.Round(MathF.Sin(a) * 3), col, .55f);
            }
        }
        for (var i = 0; i < LabLevel.Width * LabLevel.Height; i++)
            DrawOptic(Cell.At(i), Level.TileAt(i, mask), trace.Powered.Contains(i));

        if (hintCell >= 0 && step - hintAt < 24)
        {
            var (hx, hy) = Centre(Cell.At(hintCell));
            frame.Frame(hx - 4, hy - 4, 9, 9, Gold, .35f + .45f * Pulse(step * .45f));
        }
        foreach (var r in rings) r.Draw(frame);
        particles.Draw(frame);
        // Restrained moving light; the board remains readable during the celebration.
        if (sweep.Active)
        {
            for (var y = 8; y <= 57; y++)
            {
                var v = sweep.Intensity(y);
                if (v <= 0) continue;
                for (var x = 3; x < 61; x++)
                    if ((x + y) % 3 == 0) frame.Add(x, y, Theme, .12f * v);
            }
        }
        if (Phase == LabPhase.Play)
        {
            DrawCursor(seats[0].Cursor, P1, false);
            if (coop) DrawCursor(seats[1].Cursor, P2, true);
        }
    }

    private void DrawBase(Cell cell, Tile tile)
    {
        if (tile.Kind == Optic.Empty) return;
        var (x, y) = Centre(cell);
        if (tile.Kind == Optic.Wall)
        {
            frame.Fill(x - 3, y - 3, 7, 7, Color.FromArgb(15, 21, 28));
            frame.DrawLine(x - 3, y - 3, x + 3, y - 3, Steel);
            frame.DrawLine(x - 3, y - 2, x - 3, y + 3, Steel);
            for (var j = -2; j < 3; j++)
                for (var i = -2; i < 3; i++)
                    if ((i + j + 8) % 4 == 0) frame.Set(x + i, y + j, Gold, .26f);
            frame.Set(x + 3, y + 3, Color.FromArgb(81, 51, 28), 1);
            return;
        }
        frame.Fill(x - 3, y - 3, 7, 7, Color.FromArgb(12, 24, 34));
        frame.Frame(x - 3, y - 3, 7, 7, Steel, .8f);
        frame.Set(x - 3, y - 3, Glass, .48f);
        frame.Set(x + 3, y + 3, Glass, .28f);
    }

    private void DrawRay(Ray ray, float strength, bool packet)
    {
        var (ax, ay) = Centre(ray.From);
        var (bx, by) = Centre(ray.To);
        // Absorb on the chamber boundary, instead of drawing beams through the HUD.
        bx = Math.Clamp(bx, 3, 60); by = Math.Clamp(by, 9, 56);
        var dx = Math.Sign(bx - ax); var dy = Math.Sign(by - ay);
        var col = BeamColor(ray.Band);
        var dist = Math.Abs(bx - ax) + Math.Abs(by - ay);
        for (var i = 0; i <= dist; i++)
        {
            var x = ax + i * dx; var y = ay + i * dy;
            var k = (.85f + .15f * Pulse(step * .18f + (x + y) * .3f)) * strength;
            frame.Add(x, y, col, k);
            frame.Add(x - dy, y - dx, col, .28f * k);
            frame.Add(x + dy, y + dx, col, .28f * k);
            frame.Add(x - dy * 2, y - dx * 2, col, .075f * k);
            frame.Add(x + dy * 2, y + dx * 2, col, .075f * k);
            if (packet)
            {
                // Coordinate projected onto the direction: no jump at boundaries of straight cells.
                var phase = ((x * dx + y * dy - step * 2) % 17 + 17) % 17;
                if (phase <= 1) frame.Add(x, y, Color.White, phase == 0 ? .8f : .35f);
            }
        }
    }

    private void DrawOptic(Cell cell, Tile tile, bool powered)
    {
        var (x, y) = Centre(cell);
        var band = BeamColor(tile.Band);
        switch (tile.Kind)
        {
            case Optic.Emitter:
            {
                var (dx, dy) = tile.Facing switch
                {
                    Direction.East => (1, 0), Direction.South => (0, 1),
                    Direction.West => (-1, 0), _ => (0, -1)
                };
                // Recessed emitter housing, silver collar and hot emitting aperture.
                for (var i = -2; i <= 1; i++)
                for (var j = -2; j <= 2; j++)
                    frame.Set(x + dx * i - dy * j, y + dy * i + dx * j,
                        Math.Abs(j) == 2 ? Steel : ColorFx.Dim(band, i == 1 ? .8f : .20f), 1);
                frame.SetPixel(x + dx * 2, y + dy * 2, Color.White);
                frame.Add(x + dx * 3, y + dy * 3, band, .75f);
                break;
            }
            case Optic.Receiver:
            {
                var k = powered ? .78f + .22f * Pulse(step * .16f) : .48f;
                frame.Set(x, y - 2, band, k); frame.Set(x, y + 2, band, k);
                frame.Set(x - 2, y, band, k); frame.Set(x + 2, y, band, k);
                for (var i = -1; i <= 1; i++)
                for (var j = -1; j <= 1; j++)
                    frame.Set(x + i, y + j, band, powered ? .95f : .10f);
                if (powered)
                {
                    frame.SetPixel(x, y, Color.White);
                    for (var i = 0; i < 4; i++)
                    {
                        var a = step * .10f + i * MathF.PI / 2;
                        frame.Add(x + (int)MathF.Round(MathF.Cos(a) * 3), y + (int)MathF.Round(MathF.Sin(a) * 3), band, .66f);
                    }
                }
                else
                {
                    // A dark lens with a visible color-coded rim; incoming wrong-color beams
                    // cannot accidentally look like a charged receiver.
                    frame.Set(x, y, band, .21f);
                    frame.Set(x + 1, y - 1, band, .5f);
                }
                break;
            }
            case Optic.Mirror:
            case Optic.Splitter:
            {
                var split = tile.Kind == Optic.Splitter;
                var glass = split ? Gold : Glass;
                var slope = tile.Backslash ? 1 : -1;
                var hot = changedCell == cell.Index && step - changedAt < 7;
                for (var i = -2; i <= 2; i++)
                {
                    frame.Lighten(x + i, y + i * slope, glass, hot ? 1.25f : .9f);
                    frame.Add(x + i, y + i * slope + 1, glass, .16f);
                }
                // Gold cross braces distinguish a splitter at 64px; bright main diagonal shows
                // which way the reflected ray turns. Mirrors have a silver mount instead.
                if (split)
                {
                    frame.Set(x - 2, y + 2 * slope, Gold, .55f);
                    frame.Set(x + 2, y - 2 * slope, Gold, .55f);
                    frame.Set(x - 1, y - 1 * slope, Gold, .30f);
                    frame.Set(x + 1, y + 1 * -slope, Gold, .30f);
                }
                frame.Lighten(x, y, Color.White, .85f);
                break;
            }
        }
    }

    private void DrawCursor(Cell c, Color color, bool secondary)
    {
        var (x, y) = Centre(c);
        var k = .70f + .30f * Pulse(step * .21f);
        // Opposite bracket pairs keep overlapping co-op cursors distinguishable.
        for (var i = 0; i < 3; i++)
        {
            if (!secondary)
            {
                frame.Set(x - 4 + i, y - 4, color, k); frame.Set(x - 4, y - 4 + i, color, k);
                frame.Set(x + 4 - i, y + 4, color, k); frame.Set(x + 4, y + 4 - i, color, k);
            }
            else
            {
                frame.Set(x + 4 - i, y - 4, color, k); frame.Set(x + 4, y - 4 + i, color, k);
                frame.Set(x - 4 + i, y + 4, color, k); frame.Set(x - 4, y + 4 - i, color, k);
            }
        }
    }

    private void DrawHud()
    {
        frame.Fill(0, 0, 64, 7, Color.FromArgb(9, 16, 26));
        TinyFont.Draw(frame, 2, 1, Glass, $"L{levelIndex + 1:00}");
        var scoreText = score.ToString("00000");
        TinyFont.Draw(frame, 63 - TinyFont.Width(scoreText), 1, Gold, scoreText);
        var targets = Enumerable.Range(0, LabLevel.Width * LabLevel.Height)
            .Where(i => Level.TileAt(i).Kind == Optic.Receiver).ToArray();
        for (var i = 0; i < targets.Length; i++)
        {
            var target = targets[i];
            var x = 17 + i * 5;
            frame.Frame(x, 2, 3, 3, BeamColor(Level.TileAt(target).Band), .6f);
            if (trace.Powered.Contains(target)) frame.Fill(x, 2, 3, 3, BeamColor(Level.TileAt(target).Band));
        }
        frame.Fill(0, 58, 64, 6, Ink);
        string footer;
        Color color;
        if (Phase == LabPhase.Powered) { footer = "CHARGED!"; color = Active; }
        else if (step - hintAt < 25) { footer = "HINT -180"; color = Gold; }
        else if (PhaseSteps < 100) { footer = Level.Lesson; color = Theme; }
        else
        {
            var kind = Level.TileAt(seats[0].Cursor.Index, mask).Kind;
            footer = kind switch
            {
                Optic.Mirror => "GREEN: FLIP", Optic.Splitter => "GREEN: SPLIT", Optic.Receiver => "RECEIVER",
                Optic.Emitter => "LASER SOURCE", Optic.Wall => "BEAM STOP", _ => "FIND A MIRROR"
            };
            color = Glass;
        }
        TinyFont.DrawCentered(frame, 32, 59, color, footer);
    }

    private void DrawBriefing()
    {
        frame.Fill(0, 0, 64, 64, Ink);
        frame.Frame(1, 1, 62, 62, Steel);
        TinyFont.DrawCentered(frame, 32, 4, ColorFx.Dim(Aqua, .83f), "LASER", 2);
        TinyFont.DrawCentered(frame, 32, 15, ColorFx.Dim(Glass, .77f), "LAB", 2);
        // A tiny animated demonstration of the actual optical rule.
        frame.Fill(5, 29, 5, 5, ColorFx.Dim(Ruby, .35f));
        frame.DrawLine(10, 31, 33, 31, Ruby);
        frame.DrawLine(33, 31, 33, 27, Ruby);
        frame.DrawLine(31, 33, 35, 29, Glass);
        frame.DrawLine(33, 27, 48, 27, Ruby);
        frame.DrawLine(31, 29, 35, 25, Glass);
        frame.Frame(49, 25, 5, 5, Ruby, .9f);
        frame.Fill(50, 26, 3, 3, Ruby);
        frame.SetPixel(51, 27, Color.White);
        var px = 10 + step * 2 % 23;
        frame.SetPixel(px, 31, Color.White);
        TinyFont.DrawCentered(frame, 32, 36, P1, "GREEN FLIP");
        TinyFont.DrawCentered(frame, 32, 43, Ruby, "RED UNDO");
        TinyFont.DrawCentered(frame, 32, 50, Aqua, "BLUE HINT");
        TinyFont.DrawCentered(frame, 32, 57, ColorFx.Dim(Glass, .65f + .35f * Pulse(step * .17f)), "GREEN TO START");
    }

    private void DrawClear()
    {
        frame.Dim(.45f, 0, 18, 64, 28);
        frame.Fill(6, 21, 52, 22, Ink);
        frame.Frame(6, 21, 52, 22, Active, .8f);
        TinyFont.DrawCentered(frame, 32, 24, Active, "CHARGED", 1);
        TinyFont.DrawCentered(frame, 32, 32, Gold, $"+{lastAward}", 2);
    }

    private void DrawFinish()
    {
        frame.Dim(.25f);
        frame.Fill(3, 11, 58, 43, Ink);
        frame.Frame(3, 11, 58, 43, Gold, .8f);
        TinyFont.DrawCentered(frame, 32, 15, Glass, "LAB ONLINE");
        TinyFont.DrawCentered(frame, 32, 22, Active, "ALL LIT", 2);
        TinyFont.DrawCentered(frame, 32, 34, Gold, score.ToString(), 2);
        TinyFont.DrawCentered(frame, 32, 47, Glass, $"{LabCampaign.Levels.Count} CHAMBERS");
    }

    private static float Pulse(float phase) => .5f + .5f * MathF.Sin(phase);
}
