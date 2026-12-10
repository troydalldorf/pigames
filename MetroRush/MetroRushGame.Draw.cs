using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace MetroRush;

public sealed partial class MetroRushGame
{
    private static readonly Color Ink = Color.FromArgb(11, 15, 31), Night = Color.FromArgb(20, 23, 49);
    private static readonly Color Bed = Color.FromArgb(25, 30, 47), Sleeper = Color.FromArgb(43, 49, 66);
    private static readonly Color Rail = Color.FromArgb(85, 100, 118), Dust = Color.FromArgb(118, 121, 136);
    private static readonly Color Gold = Color.FromArgb(255, 197, 51), Coral = Color.FromArgb(255, 85, 61);
    private static readonly Color Jacket = Color.FromArgb(55, 241, 190), Shadow = Color.FromArgb(6, 12, 26);
    private static readonly Color[] StationLights =
    {
        Color.FromArgb(84, 147, 160), Color.FromArgb(174, 118, 77),
        Color.FromArgb(137, 104, 163), Color.FromArgb(84, 158, 139)
    };
    private static readonly Color Steel = Color.FromArgb(90, 119, 148), Glass = Color.FromArgb(27, 51, 82);

    private static void Box(IDisplay d, int x, int y, int w, int h, Color color)
    {
        int right = Math.Min(64, x + w), bottom = Math.Min(64, y + h);
        x = Math.Max(0, x);
        y = Math.Max(0, y);
        if (right > x && bottom > y)
            d.DrawRectangle(x, y, right - x, bottom - y, color, color);
    }

    // A mark crosses the runner at depth 1. The shorter late-run sightline makes
    // the track scroll faster while keeping the nearest two decisions visible.
    private int Sightline => 145 - tick / 90;
    private static float Depth(float progress) => 0.10f + 0.90f * progress * progress;
    private static int TrackX(float laneOffset, float depth) => (int)MathF.Round(32 + laneOffset * 20 * depth);
    private static int TrackY(float depth) => (int)MathF.Round(14 + 40 * depth);

    public void Draw(IDisplay d)
    {
        DrawTracks(d);
        if (phase == Phase.Ready)
        {
            Box(d, 1, 8, 62, 49, Ink);
            TinyFont.DrawCentered(d, 32, 10, Jacket, "METRO", 2);
            TinyFont.DrawCentered(d, 32, 21, Gold, "RUSH", 2);
            TinyFont.DrawCentered(d, 32, 33, Color.White, "< > CHANGE LANE");
            TinyFont.DrawCentered(d, 32, 40, Color.White, "UP JUMP/DN SLIDE");
            TinyFont.DrawCentered(d, 32, 50, Jacket, "GREEN TO RUN");
            TinyFont.DrawCentered(d, 32, 58, Gold, "BEST " + best);
            return;
        }
        DrawTraffic(d);
        DrawRunner(d);
        sparks.Draw(d);
        Box(d, 0, 0, 64, 8, Ink);
        TinyFont.Draw(d, 1, 1, tick >= 54 * 60 ? Coral : Color.White, ((Course.Duration - tick + 59) / 60).ToString() + "S");
        string score = FinalScore.ToString();
        TinyFont.Draw(d, 63 - TinyFont.Width(score), 1, coinFlash > 0 ? Color.White : Gold, score);
        if (nearFlash > 0) TinyFont.DrawCentered(d, 32, 1, Jacket, "+40");
        if (stumble > 23) TinyFont.DrawCentered(d, 32, 1, Coral, "HIT");
        if (phase != Phase.Result) return;

        Box(d, 2, 11, 60, 47, Ink);
        Box(d, 2, 11, 60, 1, Jacket);
        TinyFont.DrawCentered(d, 32, 15, Jacket, "FINISH");
        TinyFont.DrawCentered(d, 32, 23, Color.White, score, 2);
        TinyFont.DrawCentered(d, 32, 37, Gold, "BEST " + best);
        TinyFont.DrawCentered(d, 32, 48, Jacket, "GREEN RETRY");
    }

    private void DrawTracks(IDisplay d)
    {
        Box(d, 0, 0, 64, 18, Night);
        // Tiled station roof, skyline windows, and the signal above the vanishing point.
        for (int x = 0; x < 64; x += 7)
        {
            int roof = 9 + x * 13 % 7;
            Box(d, x, roof, 6, 18 - roof, Glass);
            Box(d, x + 2, roof + 1, 2, 1, Steel);
        }
        Box(d, 31, 12, 3, 5, Ink);
        Box(d, 32, 13, 1, 1, Jacket);
        Box(d, 0, 18, 64, 46, Bed);
        for (int i = 0; i <= 10; i++)
        {
            float progress = (i + tick % 18 / 18f) / 9f;
            float depth = Depth(progress);
            int y = TrackY(depth);
            if (y >= 64) continue;
            for (int laneIndex = -1; laneIndex <= 1; laneIndex++)
            {
                int center = TrackX(laneIndex, depth);
                int half = Math.Max(1, (int)(7 * depth));
                Box(d, center - half, y, half * 2 + 1, 1, Sleeper);
            }
        }
        // Platform edge lamps move apart as they approach, outside the playable lanes.
        var light = StationLights[Math.Min(3, tick / 900)];
        for (int i = 0; i < 3; i++)
        {
            float depth = Depth((i + tick % 48 / 48f) / 2.5f);
            int y = TrackY(depth) - 2;
            for (int side = -1; side <= 1; side += 2)
            {
                int x = TrackX(side * 1.72f, depth);
                Box(d, x, y, 1, Math.Max(1, (int)(4 * depth)), Steel);
                Box(d, x, y, Math.Max(1, (int)(3 * depth)), 1, light);
            }
        }
        for (int railLane = -1; railLane <= 1; railLane++)
        for (int edge = -1; edge <= 1; edge += 2)
        {
            float rail = railLane + edge * 0.29f;
            d.DrawLine(TrackX(rail, 0.1f), 18, TrackX(rail, 1.22f), 63, Rail);
        }
    }

    private void DrawTraffic(IDisplay d)
    {
        int end = cursor;
        while (end < Course.Marks.Length && Course.Marks[end].Tick <= tick + Sightline) end++;
        // Paint back to front, including objects that are passing the runner's feet.
        for (int i = end - 1; i >= 0; i--)
        {
            var mark = Course.Marks[i];
            int until = mark.Tick - tick;
            if (until < -48) break;
            if (collected[i]) continue;
            float progress = 1f - (float)until / Sightline;
            float depth = Depth(progress);
            float viewLane = mark.Lane;
            if (until < 0)
            {
                // Once abreast, the scenery sweeps past the camera. Keep a train on
                // the side the runner dodged away from until it leaves the panel.
                float passed = -until / 30f;
                depth += passed * passed;
                viewLane += (mark.Lane - lane) * passed * 0.55f;
            }
            int x = TrackX(viewLane, depth), y = TrackY(depth);
            int half = Math.Max(1, (int)MathF.Round(7 * depth));
            switch (mark.Obstacle)
            {
                case Obstacle.Train:
                    DrawTrain(d, x, y, half, depth);
                    break;
                case Obstacle.Barrier:
                    Box(d, x - half + 1, y - 2, 1, 3, Rail);
                    Box(d, x + half - 1, y - 2, 1, 3, Rail);
                    int barHeight = Math.Max(2, (int)(5 * depth));
                    Box(d, x - half, y - barHeight, 2 * half + 1, barHeight - 1, Coral);
                    for (int k = -half + 1; k < half; k += 4)
                        Box(d, x + k, y - barHeight, 2, 1, Gold);
                    break;
                case Obstacle.Gate:
                    int top = y - Math.Max(3, (int)(11 * depth));
                    Box(d, x - half, top, 1, y - top + 1, Steel);
                    Box(d, x + half, top, 1, y - top + 1, Steel);
                    Box(d, x - half, top, half * 2 + 1, Math.Max(2, (int)(6 * depth)), Glass);
                    Box(d, x - half, top + Math.Max(1, (int)(5 * depth)), half * 2 + 1, 1, Jacket);
                    break;
                default:
                    int cy = y - (int)MathF.Round(mark.Height * depth);
                    Box(d, x, cy - 1, 1, depth > 0.5f ? 3 : 1, Gold);
                    if (depth > 0.5f)
                    {
                        Box(d, x - 1, cy, 3, 1, Gold);
                        Box(d, x, cy, 1, 1, Color.LightYellow);
                    }
                    break;
            }
        }
    }

    private static void DrawTrain(IDisplay d, int x, int y, int half, float depth)
    {
        int h = Math.Max(4, (int)(18 * depth)), top = y - h;
        Box(d, x - half, top + 1, 2 * half + 1, h - 1, Steel);
        Box(d, x - half + 1, top, 2 * half - 1, 1, Color.LightSlateGray);
        Box(d, x - half + 1, top + 2, 2 * half - 1, Math.Max(1, h / 3), Glass);
        if (half >= 4) Box(d, x, top + 2, 1, h / 3, Steel);
        Box(d, x - half, y - h / 3 - 1, 2 * half + 1, 1, Coral);
        int lamp = Math.Max(1, half / 3);
        Box(d, x - half + 1, y - lamp - 1, lamp, lamp, Color.LightYellow);
        Box(d, x + half - lamp, y - lamp - 1, lamp, lamp, Color.LightYellow);
        Box(d, x - half + 1, y, 2 * half - 1, 1, Shadow);
    }

    private void DrawRunner(IDisplay d)
    {
        int x = PlayerX, feet = 54 - (int)MathF.Round(Lift);
        Box(d, x - 3, 54, 7, 2, Shadow);
        if (stumble > 0 && stumble / 4 % 2 == 0) return;
        bool crouch = slide > 0;
        int y = feet - (crouch ? 5 : 10);
        int stride = jump > 0 || crouch ? 0 : tick / 5 % 2;
        Box(d, x - 2, y, 5, 3, Coral);
        Box(d, x - 1, y + 2, 4, 2, Color.Bisque);
        Box(d, x - 3, y + 4, crouch ? 8 : 6, crouch ? 2 : 4, Jacket);
        Box(d, x - 1, y + 4, 3, crouch ? 1 : 3, Glass);
        Box(d, x - 3, feet - 2, 2, 2 + stride, Steel);
        Box(d, x + 1, feet - 2, crouch ? 4 : 2, 3 - stride, Steel);
        Box(d, x - 3, feet - 1 + stride, 2, 1, Color.White);
        Box(d, x + 1, feet - stride, crouch ? 4 : 2, 1, Color.White);
    }
}
