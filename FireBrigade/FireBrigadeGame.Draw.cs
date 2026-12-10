using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace FireBrigade;

public sealed partial class FireBrigadeGame
{
    public void Draw(IDisplay d)
    {
        Fill(d, 0, 0, 64, 64, Glass);
        DrawStreet(d);
        if (scene == Scene.Title)
        {
            DrawTitle(d);
            return;
        }

        DrawBuilding(d);
        DrawRoofCrew(d);
        if (steamAge > 0 && scene == Scene.Playing) DrawSteam(d);
        spray.Draw(d);
        DrawScore(d);
        Fill(d, 0, 34, 64, 7, Ink);
        if (scene == Scene.Saved)
            TinyFont.DrawCentered(d, 32, 35, Gold, $"ALL CLEAR +{50 * wave}");
        else if (scene == Scene.Miss)
            TinyFont.DrawCentered(d, 32, 35, Cream, missReason);
        else
            DrawPressure(d);
    }

    private void DrawBuilding(IDisplay d)
    {
        // The roof and three rows of windows line up between fixed LCD positions.
        Fill(d, 2, 17, 60, 17, Brick);
        for (int y = 20; y < 34; y += 5)
        {
            d.DrawLine(2, y, 60, y, Mortar);
            for (int x = (y % 2 == 0 ? 5 : 9); x < 60; x += 10)
                d.DrawLine(x, y - 2, x, y - 1, Mortar);
        }
        for (int i = 0; i < 3; i++)
        {
            int x = WindowX(i);
            for (int f = 1; f <= Floors; f++)
            {
                int y = FloorY(f);
                Fill(d, x - 5, y - 3, 10, 4, Ink);
                d.DrawLine(x - 4, y - 2, x - 2, y - 2, Print);
                d.DrawLine(x + 1, y - 2, x + 3, y - 2, Print);
                d.DrawLine(x - 6, y + 1, x + 5, y + 1, Cream);
                if (f <= fires[i])
                    Stamp(d, x - 2, y - 4, Flames[(tick / 4 + i + f) % Flames.Length]);
            }
            if (fires[i] >= 2)
            {
                int phase = (tick / 3 + i * 4) % 8;
                d.SetPixel(x + 2 + phase / 4, FloorY(fires[i]) - 5 - phase, Ember);
            }
        }
        d.DrawLine(1, 16, 62, 16, Ink);
        d.DrawLine(0, 17, 63, 17, Cream);
        Fill(d, 57, 11, 4, 5, Mortar);
        d.DrawLine(56, 11, 61, 11, Brick);
        int puff = tick / 7 % 4;
        d.DrawLine(58 + puff / 2, 10 - puff, 59 + puff / 2, 10 - puff, Print);
    }

    private void DrawRoofCrew(IDisplay d)
    {
        int x = WindowX(lane) - 9;
        for (int other = 0; other < 3; other++)
            if (other != lane) Stamp(d, WindowX(other) - 9, 7, Donald, Ghost);
        int bob = scene == Scene.Saved ? tick / 5 % 2 : 0;
        if (scene == Scene.Miss && missReason == "ROOF ON FIRE")
        {
            int fireX = WindowX(roofFireLane);
            for (int i = -1; i <= 1; i++)
                Stamp(d, fireX - 2 + i * 4, 13 - sceneAge / 6 % 2, Flames[(tick / 4 + i + 1) % 3]);
            bob = sceneAge / 5 % 3;
        }
        Stamp(d, x, 7 - bob, Donald);
        d.DrawLine(x + 6, 14 - bob, x + 10, 14 - bob, Ink);
        d.SetPixel(x + 10, 13 - bob, Gold);
        if (shotAge < 0) return;

        // A packet keeps its original trajectory if Donald steps away mid-flight.
        int target = WindowX(shotLane);
        for (int a = Math.Max(0, shotAge - 6); a <= shotAge; a++)
        {
            float t = a / (float)(FlightFrames - 1);
            int px = target + 1 + (int)MathF.Round(5 * MathF.Sin(MathF.PI * t));
            int py = 14 + (int)MathF.Round((FloorY(shotFloor) - 14) * t - 7 * MathF.Sin(MathF.PI * t));
            d.SetPixel(px, py, Water);
            d.SetPixel(px + 1, py, a % 3 == 0 ? Water : Foam);
        }
    }

    private void DrawSteam(IDisplay d)
    {
        int age = 10 - steamAge;
        int x = WindowX(steamLane), y = FloorY(steamFloor) - 1 - age / 3;
        int spread = 2 + age / 3;
        var color = age < 5 ? Foam : Glass;
        d.DrawLine(x - spread - 1, y, x - spread, y - 1, color);
        d.DrawLine(x + spread, y - 1, x + spread + 1, y, color);
        d.SetPixel(x, y - 2, color);
    }

    private void DrawScore(IDisplay d)
    {
        Fill(d, 0, 0, 64, 7, Ink);
        TinyFont.Draw(d, 2, 1, Cream, FinalScore.ToString("D4"));
        TinyFont.Draw(d, 28, 1, Gold, $"F{wave}");
        for (int i = 0; i < 3; i++)
        {
            int x = 46 + 6 * i;
            var color = i < 3 - misses ? Cream : Print;
            d.SetPixel(x, 1, color);
            d.SetPixel(x + 3, 1, color);
            Fill(d, x + 1, 2, 2, 3, color);
        }
    }

    private void DrawPressure(IDisplay d)
    {
        TinyFont.Draw(d, 1, 35, Cream, "P");
        d.DrawRectangle(6, 35, 14, 5, Print);
        int segments = (pressure + 29) / 30;
        for (int i = 0; i < segments; i++)
            d.DrawLine(8 + i * 2, 36, 8 + i * 2, 38, segments <= 2 ? Ember : Foam);

        string label = leakRung > 0 ? (rung < leakRung ? "LEAK UP" : "LEAK DOWN")
            : patched > 0 ? "PATCHED +5" : pressure < 80 ? "DOWN: PUMP"
            : sceneAge < 36 ? $"CALL {wave:D2}" : "AUTO SPRAY";
        TinyFont.Draw(d, 63 - TinyFont.Width(label), 35, leakRung > 0 ? Gold : Cream, label);
    }

    private void DrawStreet(IDisplay d)
    {
        // The printed city stays visible through inactive segments of the lower screen.
        for (int i = 0; i < 8; i++)
        {
            int y = 45 + (i * 7 % 6);
            Fill(d, i * 8, y, 7, 60 - y, Print);
            for (int w = 0; w < 2; w++) d.SetPixel(i * 8 + 2 + 3 * w, y + 2, Glass);
        }
        Fill(d, 0, 60, 64, 4, Mortar);
        d.DrawLine(0, 60, 63, 60, Cream);
        for (int x = 3; x < 64; x += 9) d.DrawLine(x, 62, x + 2, 62, Brick);

        // Ladder rungs, rails and the separate rubber hose that pulses up to the roof.
        for (int step = 0; step < 8; step++)
        {
            int x = 28 + 4 * step, y = 58 - 2 * step;
            d.DrawLine(x, y, x + 1, y + 3, Mortar);
        }
        d.DrawLine(26, 59, 62, 41, Ink);
        d.DrawLine(28, 62, 63, 44, Ink);
        d.DrawLine(23, 57, 33, 57, Ink);
        d.DrawLine(33, 57, 62, 42, Ink);
        d.DrawLine(62, 42, 62, 40, Ink);
        bool pumping = pressure > 0 && scene != Scene.Miss;
        if (pumping)
        {
            int pulse = tick / 2 % 14;
            for (int i = pulse; i < 30; i += 14)
                d.DrawLine(32 + i, 57 - i / 2, 34 + i, 56 - i / 2, Water);
        }

        // The engine rolls in from the right and settles onto its springs.
        if (scene == Scene.Title && sceneAge < 45)
        {
            int remaining = 45 - sceneAge;
            int offset = 30 * remaining * remaining / (45 * 45);
            d = new OffsetDisplay(d, offset, remaining > 10 ? tick / 4 % 2 : 0);
            if (offset > 1)
            {
                d.DrawLine(26, 58, 29, 58, Cream);
                d.DrawLine(29, 56, 32, 56, Print);
            }
        }
        Stamp(d, 1, 50, Engine);
        int pump = pumping ? tick / (rung == 0 ? 4 : 9) % 4 : 0;
        Stamp(d, 10, 42 + (pump == 2 ? 1 : 0), Goofy);
        d.DrawLine(18, 52, 22, 48 + pump, Ink);
        d.DrawLine(17, 51, 21, 48 + pump, Cream);
        d.SetPixel(22, 48 + pump, Gold);
        if (pressure == 0) TinyFont.Draw(d, 19, 42, Ink, "Z");

        bool beacon = tick / 6 % 2 == 0;
        Fill(d, 5, 48, 3, 2, beacon ? Gold : Red);
        if (beacon)
        {
            d.SetPixel(3, 47, Gold);
            d.SetPixel(9, 47, Gold);
            d.SetPixel(6, 45, Gold);
        }

        int mickeyX = JointX(rung) - 9, mickeyY = JointY(rung) - 6;
        if (rung == 2) mickeyY++;
        Stamp(d, mickeyX, mickeyY, Mickey);
        if (leakRung != 0 && scene != Scene.Saved)
            DrawLeak(d, JointX(leakRung), JointY(leakRung));
        if (scene == Scene.Saved)
        {
            int arrival = Math.Max(0, 18 - sceneAge / 2);
            Stamp(d, 33 + arrival, 50 - (arrival > 0 ? arrival % 2 : 0), Minnie);
            if (arrival == 0) Stamp(d, 31, 46 - sceneAge / 8 % 4, Heart);
        }
    }

    private void DrawLeak(IDisplay d, int x, int y)
    {
        bool urgent = leakAge > LeakLimit * 2 / 3;
        d.SetPixel(x, y, Gold);
        for (int j = 0; j < 3; j++)
        {
            int phase = (tick / 2 + j * 2) % 6;
            int px = x + phase;
            int py = y - 2 - (int)MathF.Round((urgent ? 5 : 3) * MathF.Sin(MathF.PI * phase / 6));
            d.SetPixel(px, py, Foam);
            d.SetPixel(px + 1, py, Water);
        }
    }

    private void DrawTitle(IDisplay d)
    {
        Fill(d, 0, 0, 64, 34, Ink);
        for (int i = 0; i < 3; i++)
        {
            int width = 4 + i * 3;
            d.DrawLine(14 - width, 7 + i * 3, 13, 7 + i * 3, Red);
            d.DrawLine(50, 7 + i * 3, 49 + width, 7 + i * 3, Red);
        }
        TinyFont.DrawCentered(d, 33, 5, Red, "FIRE", 2);
        TinyFont.DrawCentered(d, 32, 3, Gold, "FIRE", 2);
        TinyFont.DrawCentered(d, 32, 16, Cream, "BRIGADE", 2);
        string tip = (sceneAge / 80 % 4) switch
        {
            1 => "L/R AIM HOSE",
            2 => "UP/DOWN PATCH",
            3 => "DOWN TO PUMP",
            _ => "MICKEY + DONALD"
        };
        TinyFont.DrawCentered(d, 32, 28, Glass, tip);
        Fill(d, 0, 34, 64, 7, Red);
        TinyFont.DrawCentered(d, 32, 35, Cream, "GREEN TO START");
    }
}
