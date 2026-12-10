using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace Pitstop;

public sealed partial class PitstopGame
{
    private static readonly Color Ink = Color.FromArgb(16, 23, 36);
    private static readonly Color Steel = Color.FromArgb(55, 69, 84);
    private static readonly Color Paper = Color.FromArgb(224, 231, 216);
    private static readonly Color Gold = Color.FromArgb(255, 190, 57);
    private static readonly Color Mint = Color.FromArgb(84, 218, 167);
    private static readonly Color Scarlet = Color.FromArgb(239, 69, 53);
    private static readonly Color[] Liveries = { Color.DeepSkyBlue, Gold, Color.Orchid, Mint, Color.Coral };
    private static readonly string[] Stations = { "FRONT LEFT", "FRONT RIGHT", "REAR LEFT", "REAR RIGHT", "FUEL", "GO" };
    private static readonly int[] StationX = { 21, 42, 21, 42, 12, 51 };
    private static readonly int[] StationY = { 17, 17, 33, 33, 45, 45 };
    private static readonly float[] Depth = Enumerable.Range(0, 34)
        .Select(i => 20 * (33f / (i + 1) - 1)).ToArray();

    public void Draw(IDisplay d)
    {
        if (phase == Phase.Pit) DrawPit(d);
        else if (phase == Phase.Result) DrawResult(d);
        else
        {
            DrawRoad(d);
            if (phase == Phase.Grid)
            {
                Box(d, 0, 0, 64, 21, Ink);
                Center(d, 2, Gold, "PITSTOP", 2);
                Center(d, 14, Paper, $"< {Track.Name} >");
                Box(d, 0, 43, 64, 21, Ink);
                Center(d, 44, Mint, "GREEN GAS/START");
                Center(d, 51, Scarlet, "RED BRAKE");
                Center(d, 58, Color.DeepSkyBlue, "BLUE PIT");
            }
            else
            {
                DrawDashboard(d);
                if (phase == Phase.Countdown)
                {
                    Box(d, 18, 23, 29, 9, Ink);
                    for (var i = 0; i < 3; i++)
                        Box(d, 21 + 9 * i, 25, 5, 5, i < 4 - (int)Math.Ceiling(countdown) ? Scarlet : Steel);
                }
                else if (PitOpen)
                {
                    Box(d, 12, 9, 39, 7, Ink);
                    Center(d, 10, Color.DeepSkyBlue, "BLUE PIT");
                }
            }
        }
    }

    private int RoadCenter(float scale, float depth) =>
        32 + (int)MathF.Round(-lane * 28 * scale + Track.Curve(distance + Math.Min(depth, 120))
            * 23 * (1 - scale) * (1 - scale));

    private void DrawRoad(IDisplay d)
    {
        Box(d, 0, 0, 64, 18, Track.Sky);
        Box(d, 44, 9, 6, 5, Gold);
        // A low ridgeline leaves the bend visible above the approaching cars.
        for (var x = 0; x < 64; x++)
        {
            var ridge = Math.Abs((x + 4 * course) % 23 - 11) / 3 + Math.Abs(x % 9 - 4) / 2;
            d.DrawLine(x, 14 + ridge / 2, x, 17, Steel);
        }
        for (var i = 0; i < Depth.Length; i++)
        {
            var y = 18 + i;
            var scale = (i + 1) / 33f;
            var z = Depth[i];
            var world = distance + z;
            var stripe = (int)(world / 10) % 2 == 0;
            var center = RoadCenter(scale, z);
            var half = 2 + (int)(33 * scale);
            var verge = Math.Max(1, (int)(3 * scale));
            d.DrawLine(0, y, 63, y, Track.Grass);
            Span(d, center - half - verge, center + half + verge, y, stripe ? Scarlet : Paper);
            Span(d, center - half, center + half, y, stripe ? Steel : Color.FromArgb(60, 74, 88));
            // A blue strip on the outside of the straight marks the pit entrance.
            if (world % Circuit.Length >= .80f * Circuit.Length)
                Span(d, center + half + verge + 1, center + half + verge + 1 + (int)(5 * scale), y, Color.SteelBlue);
            if (stripe)
            {
                Span(d, center - half / 3, center - half / 3, y, Paper);
                Span(d, center + half / 3, center + half / 3, y, Paper);
            }
            if (world % Circuit.Length < 3 && i > 5)
            {
                var size = Math.Max(1, half / 6);
                for (var x = center - half; x <= center + half; x += size)
                    Span(d, x, Math.Min(x + size - 1, center + half), y,
                        ((x - center + half) / size + y) % 2 == 0 ? Ink : Paper);
            }
        }

        var nextPost = 36 - distance % 36;
        for (var z = nextPost + 108; z >= nextPost - .01f; z -= 36)
        {
            var scale = 20 / (20 + z);
            var center = RoadCenter(scale, z);
            var offset = 3 + (int)(43 * scale);
            var baseY = 17 + (int)(33 * scale);
            var height = 1 + (int)(6 * scale);
            for (var side = -1; side <= 1; side += 2)
            {
                var x = center + side * offset;
                if (x < 0 || x > 63) continue;
                d.DrawLine(x, baseY - height, x, baseY, Paper);
                d.SetPixel(x, baseY - height, Scarlet);
            }
        }
        // Draw the most distant rival first, including rivals a lap ahead or behind.
        foreach (var i in Enumerable.Range(0, rivals.Length).OrderByDescending(i => Gap(rivals[i])))
        {
            var r = rivals[i];
            var z = Gap(r);
            if (z < 0 || z > 140 || r.PitTime > 0 || r.Distance >= Circuit.Finish) continue;
            var scale = 20 / (20 + z);
            var x = RoadCenter(scale, z) + (int)MathF.Round(r.Lane * 28 * scale);
            var y = 17 + (int)MathF.Round(33 * scale);
            DrawCar(d, x, y, scale, Liveries[i], false);
        }
        var paint = contactDelay > 0 && (int)(contactDelay * 12) % 2 == 1 ? Gold : Scarlet;
        DrawCar(d, 32, phase == Phase.Grid ? 42 : 50, 1, paint, true);
    }

    private void DrawCar(IDisplay d, int x, int y, float scale, Color paint, bool player)
    {
        int S(int n) => (int)MathF.Round(n * scale);
        void Part(int left, int top, int right, int bottom, Color color)
        {
            for (var row = y + S(top); row <= y + S(bottom); row++)
                Span(d, x + S(left), x + S(right), row, color);
        }

        Part(-5, -6, 5, -5, paint); // front wing
        Part(-5, -5, -4, -3, Ink);
        Part(4, -5, 5, -3, Ink);
        Part(-2, -7, 2, -1, paint);
        Part(0, -7, 0, -4, Paper);
        Part(-1, -4, 1, -3, Gold); // helmet and visor
        Part(-1, -3, 1, -3, Ink);
        Part(-6, -2, 6, -1, paint);
        Part(-6, -3, -4, 0, Ink);
        Part(4, -3, 6, 0, Ink);
        if (player)
        {
            d.SetPixel(x - 5, y - 5, TireColor(tires[0]));
            d.SetPixel(x + 5, y - 5, TireColor(tires[1]));
            d.DrawLine(x - 5, y - 2, x - 5, y, TireColor(tires[2]));
            d.DrawLine(x + 5, y - 2, x + 5, y, TireColor(tires[3]));
        }
    }

    private void DrawDashboard(IDisplay d)
    {
        Box(d, 0, 0, 64, 8, Ink);
        TinyFont.Draw(d, 1, 1, Paper, $"L{Math.Min(LapIndex + 1, Circuit.Laps)}/{Circuit.Laps}");
        TinyFont.Draw(d, 32, 1, Gold, $"POS {Place}/6");
        Box(d, 0, 52, 64, 12, Ink);
        TinyFont.Draw(d, 1, 53, Paper, "FUEL");
        TinyFont.Draw(d, 33, 56, Paper, $"{(int)(speed * 3.6f),3} KMH");
        Gauge(d, 1, 60, 29, fuel / 100, fuel < 32 ? Scarlet : Mint);
        var progress = distance % Circuit.Length / Circuit.Length;
        Span(d, 0, (int)(progress * 63), 7, Mint);
    }

    private void DrawPit(IDisplay d)
    {
        Box(d, 0, 0, 64, 64, Ink);
        TinyFont.Draw(d, 2, 1, Gold, "PIT LANE");
        TinyFont.Draw(d, 41, 1, Paper, $"POS {Place}");
        Box(d, 3, 10, 58, 30, Steel);
        d.DrawLine(7, 11, 7, 38, Gold);
        d.DrawLine(56, 11, 56, 38, Gold);
        // Overhead open-wheel chassis. Tire markers use the same colors as the driving view.
        Box(d, 23, 12, 18, 3, Scarlet);
        Box(d, 29, 11, 6, 25, Scarlet);
        Box(d, 27, 22, 10, 9, Scarlet);
        Box(d, 31, 12, 2, 9, Paper);
        Box(d, 30, 23, 4, 5, Ink);
        Box(d, 31, 24, 2, 2, Gold);
        Box(d, 22, 35, 20, 3, Scarlet);
        for (var i = 0; i < 4; i++)
        {
            var x = StationX[i];
            var y = StationY[i];
            Box(d, x - 2, y - 3, 5, 7, Ink);
            if (removedWheel == i) d.DrawLine(x - 1, y, x + 1, y, Paper);
            else Box(d, x - 1, y - 2, 3, 5, TireColor(tires[i]));
        }
        TinyFont.Draw(d, 5, 43, Mint, removedWheel < 0 ? "FUEL" : "RACK");
        TinyFont.Draw(d, 47, 43, Paper, "GO");
        var sx = StationX[station];
        var sy = StationY[station];
        var width = station < 4 ? 9 : 19;
        d.DrawRectangle(sx - width / 2, sy - 5, width, 11, Gold);
        // The mechanic stands beside the selected job, carrying the old tire or its replacement.
        var mechanicX = sx < 32 ? sx + width / 2 + 3 : sx - width / 2 - 3;
        Box(d, mechanicX - 1, sy - 3, 3, 2, Gold);
        Box(d, mechanicX - 1, sy - 1, 3, 4, Paper);
        if (removedWheel >= 0)
            Box(d, mechanicX, sy, 3, 3, carryingSpare ? Color.DeepSkyBlue : Scarlet);
        Gauge(d, 2, 52, 60, station < 4 ? tires[station] / 100 : fuel / 100,
            station < 4 ? TireColor(tires[station]) : Mint);
        Center(d, 58, Paper, PitPrompt());
    }

    private string PitPrompt()
    {
        if (removedWheel >= 0)
        {
            if (!carryingSpare) return station == 4 ? "GREEN FOR SPARE" : "TAKE TO RACK";
            return station == removedWheel ? "GREEN TO FIT" : "FIT " + Stations[removedWheel];
        }
        if (station == 5) return "GREEN TO EXIT";
        if (station == 4) return "HOLD GREEN FUEL";
        if ((int)raceTime % 4 < 2) return Stations[station];
        return tires[station] >= 100 ? "FRESH TIRE" : "GREEN TO REMOVE";
    }

    private void DrawResult(IDisplay d)
    {
        Box(d, 0, 0, 64, 64, Ink);
        for (var x = 0; x < 64; x += 4)
        {
            Box(d, x, x % 8 == 0 ? 0 : 4, 4, 4, Paper);
            Box(d, x, x % 8 == 0 ? 48 : 52, 4, 4, Paper);
        }
        Center(d, 11, Gold, Track.Name);
        Center(d, 20, Paper, result, result == "FINISH" ? 2 : 1);
        Center(d, 33, Mint, $"POS {Place}/6");
        Center(d, 41, Paper, $"{(int)raceTime / 60}:{(int)raceTime % 60:D2}  {FinalScore} PTS");
        Center(d, 58, Mint, "GREEN NEXT");
    }

    private static Color TireColor(float health) => health > 65 ? Color.DeepSkyBlue :
        health > 35 ? Mint : health > 18 ? Gold : Scarlet;

    private static void Span(IDisplay d, int left, int right, int y, Color color)
    {
        left = Math.Max(0, left);
        right = Math.Min(63, right);
        if (left <= right) d.DrawLine(left, y, right, y, color);
    }

    private static void Box(IDisplay d, int x, int y, int w, int h, Color c) =>
        d.DrawRectangle(x, y, w, h, c, c);

    private static void Center(IDisplay d, int y, Color color, string text, int scale = 1) =>
        TinyFont.DrawCentered(d, 32, y, color, text, scale);

    private static void Gauge(IDisplay d, int x, int y, int width, float fraction, Color color)
    {
        Box(d, x, y, width, 3, Steel);
        var filled = (int)MathF.Round(width * Math.Clamp(fraction, 0, 1));
        if (filled > 0) Box(d, x, y, filled, 3, color);
    }
}
