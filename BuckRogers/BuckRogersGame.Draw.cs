using System.Drawing;
using Core.Display;
using Core.Fonts;

public sealed partial class BuckRogersGame
{
    private const int Horizon = 19, Ground = 55;
    private static readonly Color Night = Color.FromArgb(9, 9, 28);
    private static readonly Color Violet = Color.FromArgb(62, 31, 91);
    private static readonly Color Soil = Color.FromArgb(47, 24, 31);
    private static readonly Color Rail = Color.FromArgb(164, 71, 41);
    private static readonly Color Ice = Color.FromArgb(99, 211, 238);
    private static readonly Color Steel = Color.FromArgb(76, 96, 148);

    private static Point Project(float x, float height, float scale) => new(
        32 + (int)MathF.Round(x * scale),
        Horizon + (int)MathF.Round((Ground - Horizon - height) * scale));

    private float Scale(Contact c) => stage == Stage.MotherShip
        ? BossScale + (1 - BossScale) * c.Progress
        : 0.1f + 0.9f * c.Progress * c.Progress;

    public void Draw(IDisplay d)
    {
        bool surface = stage is Stage.Pylons or Stage.Title;
        d.DrawRectangle(0, 0, 64, 64, Night, Night);
        DrawStars(d, surface);
        if (surface) DrawGround(d);
        if (stage == Stage.Title)
        {
            d.DrawRectangle(0, 0, 64, 17, Night, Night);
            TinyFont.DrawCentered(d, 32, 3, Color.Gold, "BUCK ROGERS");
            TinyFont.DrawCentered(d, 32, 11, Ice, "PLANET OF ZOOM");
            DrawFighter(d, new Point(32, 33));
            d.DrawRectangle(0, 42, 64, 22, Night, Night);
            TinyFont.DrawCentered(d, 32, 43, Ice, "STICK TO FLY");
            TinyFont.DrawCentered(d, 32, 50, Color.DeepSkyBlue, "BLUE BOOST");
            TinyFont.DrawCentered(d, 32, 57, Color.LimeGreen, "GREEN START/FIRE");
            return;
        }

        if (stage == Stage.MotherShip) DrawMotherShip(d);
        for (int i = contacts.Count - 1; i >= 0; i--) DrawContact(d, contacts[i]);
        if (stage is Stage.Saucers or Stage.MotherShip)
        {
            float range = stage == Stage.Saucers && contacts.Count > 0 ? Scale(contacts[0]) : BossScale;
            var sight = Project(shipX, altitude, range);
            d.DrawLine(sight.X - 4, sight.Y - 1, sight.X - 4, sight.Y + 1, Color.Teal);
            d.DrawLine(sight.X + 4, sight.Y - 1, sight.X + 4, sight.Y + 1, Color.Teal);
        }
        var pilot = Project(shipX, altitude, 1);
        if (surface)
        {
            var shadow = Project(shipX, 0, 1);
            d.DrawLine(shadow.X - 4, shadow.Y, shadow.X + 4, shadow.Y, Color.FromArgb(24, 15, 26));
        }
        if (beamTime > 0)
        {
            d.DrawLine(pilot.X - 3, pilot.Y, beamEnd.X, beamEnd.Y, Ice);
            d.DrawLine(pilot.X + 3, pilot.Y, beamEnd.X, beamEnd.Y, Color.LightCyan);
        }
        if (stage != Stage.Lost && (shield / 3) % 2 == 0) DrawFighter(d, pilot);
        if (burstTime > 0) DrawBurst(d);

        if (stage is Stage.Lost or Stage.Victory)
        {
            d.DrawRectangle(0, 18, 64, 15, Violet, Night);
            TinyFont.DrawCentered(d, 32, 23, Color.Gold, stage == Stage.Victory ? "ZOOM LIBERATED" : "FIGHTER LOST");
            return;
        }
        DrawHud(d);
        if (stageAge < 48)
        {
            string order = stage switch { Stage.Pylons => "FLY BETWEEN", Stage.Saucers => "HUNT SAUCERS", _ => "HIT THE ENGINES" };
            TinyFont.DrawCentered(d, 32, 8, Color.WhiteSmoke, order);
        }
    }

    private void DrawStars(IDisplay d, bool surface)
    {
        int count = surface ? 13 : 38;
        for (int i = 0; i < count; i++)
        {
            int x = (13 + i * 29) % 64;
            int y = surface ? 1 + i * 7 % 17 : (i * 19 + (int)travel / (4 + i % 4)) % 58;
            d.SetPixel(x, y, i % 5 == 0 ? Ice : Steel);
        }
        d.DrawCircle(52, 12, 3, Color.LightSalmon, Color.IndianRed);
        d.DrawLine(47, 14, 57, 10, Color.SandyBrown);
    }

    private void DrawGround(IDisplay d)
    {
        d.DrawRectangle(0, Horizon, 64, 59 - Horizon, Soil, Soil);
        for (int x = 0; x < 64; x++)
        {
            int ridge = 1 + Math.Abs((x + 4) % 14 - 7) / 2 + Math.Abs(x % 21 - 10) / 3;
            d.DrawLine(x, Horizon - ridge, x, Horizon, Violet);
        }
        for (int i = 0; i < 7; i++)
        {
            float depth = (i + travel % 24 / 24f) / 7;
            int y = Horizon + (int)(39 * depth * depth);
            d.DrawLine(0, y, 63, y, Rail);
        }
        for (int edge = -2; edge <= 2; edge++)
            d.DrawLine(32, Horizon, 32 + edge * 29, 58, Rail);
    }

    private void DrawContact(IDisplay d, Contact c)
    {
        float scale = Scale(c);
        var p = Project(c.X, c.Altitude, scale);
        if (c.Hopper)
        {
            int r = Math.Max(1, (int)(4 * scale));
            d.DrawLine(p.X - r, p.Y + r, p.X, p.Y - 1, Color.Chartreuse);
            d.DrawLine(p.X + r, p.Y + r, p.X, p.Y - 1, Color.Chartreuse);
            d.SetPixel(p.X, p.Y, Color.Gold);
        }
        else if (stage == Stage.Pylons)
        {
            int half = Math.Max(1, (int)MathF.Round(GateHalfWidth * scale));
            int height = Math.Max(2, (int)(24 * scale));
            DrawPost(d, p.X - half, p.Y, height);
            DrawPost(d, p.X + half, p.Y, height);
        }
        else if (stage == Stage.Saucers)
        {
            int r = Math.Max(1, (int)MathF.Round(5 * scale));
            d.DrawLine(p.X - r, p.Y, p.X + r, p.Y, Color.Orchid);
            d.DrawLine(p.X - r / 2, p.Y - 1, p.X + r / 2, p.Y - 1, Ice);
            d.SetPixel(p.X, p.Y + 1, InSights(c.X, c.Altitude, 5) ? Color.Lime : Color.MediumPurple);
        }
        else
        {
            d.DrawLine(p.X - 1, p.Y - 2, p.X, p.Y, Color.OrangeRed);
            d.SetPixel(p.X, p.Y + 1, Color.Gold);
        }
    }

    private static void DrawPost(IDisplay d, int x, int y, int height)
    {
        d.DrawLine(x, y - height, x, y, Color.DeepSkyBlue);
        if (height > 8) d.DrawLine(x + 1, y - height + 2, x + 1, y, Steel);
        d.DrawLine(x - 1, y - height, x + 1, y - height, Color.LightCyan);
    }

    private void DrawMotherShip(IDisplay d)
    {
        var p = Project(BossX, BossAltitude, BossScale);
        d.DrawLine(p.X - 10, p.Y + 2, p.X - 4, p.Y - 2, Steel);
        d.DrawLine(p.X + 10, p.Y + 2, p.X + 4, p.Y - 2, Steel);
        d.DrawRectangle(p.X - 6, p.Y - 2, 13, 5, Color.Orchid, Violet);
        d.DrawLine(p.X - 3, p.Y - 3, p.X + 3, p.Y - 3, Ice);
        d.DrawLine(p.X - 2, p.Y, p.X + 2, p.Y, Ice);
        for (int i = 0; i < engineArmor.Length; i++)
        {
            var engine = Project(EngineX(i), EngineAltitude(i), BossScale);
            var glow = engineArmor[i] == 0 ? Steel :
                InSights(EngineX(i), EngineAltitude(i), 4.5f) ? Color.Lime : Color.Orange;
            d.DrawLine(engine.X - 1, engine.Y, engine.X + 1, engine.Y, glow);
        }
    }

    private void DrawFighter(IDisplay d, Point p)
    {
        int x = p.X, y = p.Y;
        d.DrawLine(x - 5, y + 2, x - 1, y - 1, Steel);
        d.DrawLine(x + 5, y + 2, x + 1, y - 1, Steel);
        d.DrawLine(x - 5, y + 2, x + 5, y + 2, Ice);
        d.DrawLine(x, y - 4, x, y + 2, Color.WhiteSmoke);
        d.DrawLine(x - 1, y, x + 1, y, Color.DodgerBlue);
        d.SetPixel(x - 4, y + 1, Color.OrangeRed);
        d.SetPixel(x + 4, y + 1, Color.OrangeRed);
        d.DrawLine(x, y + 3, x, y + 3 + frame % 2, Color.Gold);
    }

    private void DrawBurst(IDisplay d)
    {
        int r = 2 + (14 - burstTime) / 2;
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                d.DrawLine(burst.X + dx * r / 2, burst.Y + dy * r / 2,
                    burst.X + dx * r, burst.Y + dy * r, burstTime % 3 == 0 ? Color.Gold : Color.OrangeRed);
    }

    private void DrawHud(IDisplay d)
    {
        d.DrawRectangle(0, 0, 64, 7, Night, Night);
        string objective = stage switch { Stage.Pylons => "GATE", Stage.Saucers => "UFO", _ => "BOSS" };
        TinyFont.Draw(d, 0, 1, Ice, $"{objective} {remaining}");
        string points = FinalScore.ToString();
        TinyFont.Draw(d, 64 - TinyFont.Width(points), 1, Color.Gold, points);
        d.DrawRectangle(0, 58, 64, 6, Night, Night);
        TinyFont.Draw(d, 0, 59, Color.Silver, "F");
        d.DrawRectangle(5, 60, 34, 3, Steel);
        int fill = 32 * fuel / FullTank;
        if (fill > 0) d.DrawLine(6, 61, 5 + fill, 61, fuel < FullTank / 4 ? Color.OrangeRed : Color.LimeGreen);
        for (int i = 0; i < lives; i++)
        {
            int x = 47 + 6 * i;
            d.DrawLine(x - 2, 63, x, 59, Ice);
            d.DrawLine(x, 59, x + 2, 63, Ice);
        }
    }
}
