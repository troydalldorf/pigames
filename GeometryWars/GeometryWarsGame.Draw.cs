using System.Drawing;
using System.Numerics;
using Core.Display;
using Core.Fonts;

namespace GeometryWars;

public sealed partial class GeometryWarsGame
{
    private static readonly Color Hull = Color.FromArgb(115, 236, 255);
    private static readonly Color Gold = Color.FromArgb(255, 191, 68);
    private static readonly Color Grid = Color.FromArgb(13, 28, 55);
    private static readonly Color Rim = Color.FromArgb(38, 71, 110);
    private static readonly Color Gem = Color.FromArgb(143, 255, 67);
    private static Color Tint(Kind k) => k switch
    {
        Kind.Diamond => Color.DeepSkyBlue, Kind.Spinner => Color.OrangeRed,
        Kind.Splitter => Color.Orchid, _ => Color.HotPink
    };

    public void Draw(IDisplay d)
    {
        for (int x = 7; x < 64; x += 8) d.DrawLine(x, 7, x, 63, Grid);
        for (int y = 15; y < 64; y += 8) d.DrawLine(0, y, 63, y, Grid);
        d.DrawRectangle(0, 7, 64, 57, Rim);
        if (phase == Phase.Ready)
        {
            TinyFont.DrawCentered(d, 32, 9, Hull, "GEOMETRY", 2);
            TinyFont.DrawCentered(d, 32, 21, Color.White, "WARS", 2);
            TinyFont.DrawCentered(d, 32, 36, Hull, "STICK TO MOVE");
            TinyFont.DrawCentered(d, 32, 43, Gem, "GREEN TO FIRE");
            TinyFont.DrawCentered(d, 32, 50, Color.DeepSkyBlue, "BLUE LOCKS AIM");
            TinyFont.DrawCentered(d, 32, 57, Gold, "RED BOMB");
            return;
        }

        foreach (var geom in geoms)
        {
            if (geom.Life < 24 && (tick & 4) == 0) continue;
            int x = (int)geom.Position.X, y = (int)geom.Position.Y;
            d.SetPixel(x, y, Gem);
            d.SetPixel(x + 1, y - 1, Color.ForestGreen);
        }
        foreach (var shot in shots)
        {
            var tail = shot.Position - shot.Velocity * 0.7f;
            d.DrawLine(Math.Clamp((int)tail.X, 1, 62), Math.Clamp((int)tail.Y, 8, 62),
                (int)shot.Position.X, (int)shot.Position.Y, Color.LightCyan);
        }
        foreach (var e in enemies) DrawEnemy(d, e);
        blast?.Draw(d);
        sparks.Draw(d);
        if (phase == Phase.Playing && (shield == 0 || shield % 6 < 4)) DrawShip(d);

        d.DrawRectangle(0, 0, 64, 7, Color.Black, Color.Black);
        TinyFont.Draw(d, 1, 1, Color.White, FinalScore.ToString());
        TinyFont.Draw(d, 31, 1, Gem, $"X{multiplier}");
        for (int i = 0; i < lives; i++) d.DrawLine(44 + i * 3, 2, 44 + i * 3, 4, Hull);
        for (int i = 0; i < bombs; i++) d.DrawRectangle(54 + i * 3, 2, 2, 2, Gold, Gold);

        if (phase == Phase.Over)
        {
            d.DrawRectangle(5, 22, 54, 24, Grid, Color.Black);
            TinyFont.DrawCentered(d, 32, 27, Hull, "SHIP LOST");
            TinyFont.DrawCentered(d, 32, 36, Gold, $"WAVE {wave}");
        }
        else if (remaining >= Math.Min(8 + wave * 3, 40) - 1)
            TinyFont.DrawCentered(d, 32, 12, Hull, $"WAVE {wave}");
    }

    private void DrawShip(IDisplay d)
    {
        Vector2 side = new(-aim.Y, aim.X);
        Vector2 tip = ship + aim * 3;
        Vector2 left = ship - aim * 2 + side * 2;
        Vector2 right = ship - aim * 2 - side * 2;
        Line(d, left, tip, Hull);
        Line(d, tip, right, Hull);
        Line(d, left, ship, Color.Teal);
        Line(d, ship, right, Color.Teal);
        if (stick != Vector2.Zero && tick % 4 < 2)
        {
            var exhaust = ship - aim * 3;
            d.SetPixel((int)exhaust.X, (int)exhaust.Y, Gold);
        }
    }

    private static void Line(IDisplay d, Vector2 a, Vector2 b, Color color) =>
        d.DrawLine((int)MathF.Round(a.X), (int)MathF.Round(a.Y),
            (int)MathF.Round(b.X), (int)MathF.Round(b.Y), color);

    private void DrawEnemy(IDisplay d, Enemy e)
    {
        int x = (int)e.Position.X, y = (int)e.Position.Y;
        Color color = Tint(e.Kind);
        if (e.Age < 12)
        {
            d.SetPixel(x, y, color);
            if ((e.Age / 3) % 2 == 0) d.DrawRectangle(x - 2, y - 2, 5, 5, Rim);
            return;
        }
        switch (e.Kind)
        {
            case Kind.Spinner:
                float angle = e.Age * 0.14f;
                for (int i = 0; i < 3; i++)
                {
                    float a = angle + i * MathF.Tau / 3;
                    Line(d, e.Position, e.Position + new Vector2(MathF.Cos(a), MathF.Sin(a)) * 2.6f, color);
                }
                break;
            case Kind.Splitter:
                d.DrawRectangle(x - 2, y - 2, 5, 5, color);
                d.SetPixel(x, y, Color.White);
                break;
            case Kind.Shard:
                d.DrawLine(x - 1, y - 1, x + 1, y + 1, color);
                d.DrawLine(x - 1, y + 1, x + 1, y - 1, color);
                break;
            default:
                d.DrawLine(x, y - 2, x + 2, y, color);
                d.DrawLine(x + 2, y, x, y + 2, color);
                d.DrawLine(x, y + 2, x - 2, y, color);
                d.DrawLine(x - 2, y, x, y - 2, color);
                break;
        }
    }
}
