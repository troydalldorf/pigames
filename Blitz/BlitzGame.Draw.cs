using System.Drawing;
using Blitz.Bits;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Blitz;

public partial class BlitzGame
{
    private static readonly Color Gold = Color.FromArgb(255, 196, 0);
    private static readonly Color Danger = Color.FromArgb(255, 40, 30);

    private static readonly Dictionary<Material, Color> Walls = new()
    {
        [Material.Brick] = Color.FromArgb(150, 38, 38),
        [Material.Steel] = Color.FromArgb(115, 125, 135),
        [Material.Glass] = Color.FromArgb(50, 130, 180),
        [Material.Fuel] = Color.FromArgb(230, 120, 20),
    };

    private static readonly Dictionary<Material, Color> Roofs = new()
    {
        [Material.Brick] = Color.FromArgb(200, 70, 60),
        [Material.Steel] = Color.FromArgb(170, 180, 190),
        [Material.Glass] = Color.FromArgb(150, 215, 245),
        [Material.Fuel] = Color.FromArgb(255, 170, 60),
    };

    // Effects.
    private readonly Particles debris = new(gravity: 0.09f);
    private readonly Particles dust = new(gravity: 0.03f, maxParticles: 120);
    private readonly Particles smoke = new(gravity: -0.004f, maxParticles: 160);
    private readonly Particles sparks = new(gravity: 0.025f, maxParticles: 200);
    private readonly FloatingText pops = new();
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly Banner banner = new();
    private string bannerText = "";
    private readonly Afterimage trails = new(0.3f);
    private readonly List<Ring> rings = new();
    private readonly Starfield stars = new(22, -1, 0, seed: 7) { Speed = 0.02f };
    private readonly float[] clouds = { 6, 30, 50 };

    private void UpdateEffects()
    {
        debris.Update();
        dust.Update();
        smoke.Update();
        sparks.Update();
        pops.Update();
        shake.Update();
        flash.Update();
        banner.Update();
        trails.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        stars.Update();
        for (var i = 0; i < clouds.Length; i++) clouds[i] = clouds[i] < -12 ? 66 : clouds[i] - 0.03f * (i + 1);
    }

    public void Draw(IDisplay display)
    {
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);

        DrawSky(d);
        if (blimp != null) Art.Draw(d, Art.Blimp, (int)blimp.X, (int)blimp.Y, Art.BlimpPalette);
        DrawCity(d);
        DrawGround(d);
        trails.Draw(d);
        foreach (var b in bombs) Art.Draw(d, b.Mega ? Art.Mega : Art.Bomb, (int)b.X - 1, (int)b.Y);
        smoke.Draw(d);
        DrawPlane(d);
        DrawPilot(d);
        dust.Draw(d);
        debris.Draw(d);
        sparks.Draw(d);
        foreach (var r in rings) r.Draw(d);

        pops.Draw(display);
        DrawHud(display);
        banner.Draw(display, 28);
        if (CurrentPhase == Phase.Over && InPhase > 30) Message(display, 28, "GAME OVER", Steps % 20 < 12 ? Color.White : Danger);
    }

    private void DrawSky(IDisplay d)
    {
        if (Night)
        {
            stars.Draw(d);
            // The moon, and two searchlights sweeping from the ground.
            d.DrawCircle(53, 15, 3, Color.FromArgb(70, 70, 55), Color.FromArgb(70, 70, 55));
            d.SetPixel(52, 14, Color.FromArgb(50, 50, 40));
            Searchlight(d, 12, Steps * 0.021f);
            Searchlight(d, 51, Steps * 0.017f + 2f);
        }
        else
        {
            var cloud = Color.FromArgb(38, 40, 52);
            for (var i = 0; i < clouds.Length; i++)
            {
                var x = (int)clouds[i];
                var y = 10 + i * 6;
                d.DrawRectangle(x + 2, y, 5, 1, cloud, cloud);
                d.DrawRectangle(x, y + 1, 10, 2, cloud, cloud);
            }
        }
    }

    private static void Searchlight(IDisplay d, int baseX, float t)
    {
        var angle = MathF.Sin(t) * 0.5f;
        var color = Color.FromArgb(28, 28, 44);
        for (var y = City.GroundY - 1; y > 8; y--)
        {
            var x = (int)MathF.Round(baseX + (City.GroundY - y) * MathF.Tan(angle));
            if (x < 0 || x > 63) break;
            d.SetPixel(x, y, color);
            if (y < 40 && x + 1 <= 63) d.SetPixel(x + 1, y, color);
        }
    }

    private void DrawCity(IDisplay d)
    {
        for (var c = 0; c < City.Columns; c++)
        {
            var x0 = c * City.ColumnWidth;
            var floors = City.Floors(c);
            var shown = CurrentPhase == Phase.Intro ? Math.Clamp((Steps - riseStart - c * 3) / 2, 0, floors) : floors;
            if (shown == 0 && rubble[c])
            {
                var rock = Color.FromArgb(80, 75, 70);
                d.DrawRectangle(x0 + 1, City.GroundY - 1, 5, 1, rock, rock);
                d.SetPixel(x0 + 3, City.GroundY - 2, rock);
                d.SetPixel(x0 + 5, City.GroundY - 2, Color.FromArgb(60, 55, 50));
            }
            var danger = InDanger(c) && Steps % 8 < 4;
            for (var f = 0; f < shown; f++)
            {
                var top = City.GroundY - (f + 1) * City.FloorHeight;
                DrawFloor(d, x0, top, City.FloorAt(c, f), c, f, roof: f == shown - 1, danger);
            }
        }
    }

    private void DrawFloor(IDisplay d, int x0, int y0, Material m, int column, int floor, bool roof, bool danger)
    {
        var wall = Walls[m];
        d.DrawRectangle(x0, y0, City.BuildingWidth, City.FloorHeight, wall, wall);
        if (roof) d.DrawRectangle(x0, y0, City.BuildingWidth, 1, danger ? Danger : Roofs[m], danger ? Danger : Roofs[m]);

        switch (m)
        {
            case Material.Brick:
                for (var i = 1; i < City.BuildingWidth; i += 2)
                {
                    var window = WindowColor(column, floor, i, Color.FromArgb(255, 200, 80), Color.FromArgb(25, 8, 8));
                    d.SetPixel(x0 + i, y0 + 1, window);
                    d.SetPixel(x0 + i, y0 + 2, window);
                }
                break;
            case Material.Steel:
                var band = WindowColor(column, floor, 0, Color.FromArgb(120, 200, 255), Color.FromArgb(30, 70, 110));
                d.DrawRectangle(x0, y0 + 1, City.BuildingWidth, 2, band, band);
                d.SetPixel(x0 + 3, y0 + 1, wall);
                d.SetPixel(x0 + 3, y0 + 2, wall);
                break;
            case Material.Glass:
                d.SetPixel(x0 + 1, y0 + (roof ? 1 : 0), Color.FromArgb(170, 230, 255));
                d.SetPixel(x0 + 1, y0 + 2, Color.FromArgb(170, 230, 255));
                if (Night) d.SetPixel(x0 + 4, y0 + 2, WindowColor(column, floor, 4, Color.FromArgb(200, 240, 255), wall));
                break;
            case Material.Fuel:
                // A round tank with a hazard stripe.
                d.SetPixel(x0, y0 + (roof ? 1 : 0), Color.Black);
                d.SetPixel(x0 + 6, y0 + (roof ? 1 : 0), Color.Black);
                d.SetPixel(x0, y0 + 3, Color.Black);
                d.SetPixel(x0 + 6, y0 + 3, Color.Black);
                for (var i = 1; i < 6; i += 2) d.SetPixel(x0 + i, y0 + 2, Color.FromArgb(110, 45, 10));
                break;
        }
    }

    /// <summary>Windows: dark by day; by night most are lit, and now and then one flickers.</summary>
    private Color WindowColor(int column, int floor, int i, Color lit, Color dark)
    {
        if (!Night) return dark;
        var seed = column * 31 + floor * 7 + i * 3;
        if (seed * 2654435761u % 5 == 0) return dark;
        return ColorFx.Twinkle(Steps, seed, 90, 3) ? dark : lit;
    }

    private void DrawGround(IDisplay d)
    {
        var grass = Color.FromArgb(40, 140, 40);
        var dark = Color.FromArgb(22, 80, 22);
        var soil = Color.FromArgb(40, 28, 14);
        d.DrawRectangle(0, City.GroundY, 64, 1, grass, grass);
        d.DrawRectangle(0, City.GroundY + 1, 64, 1, dark, dark);
        d.DrawRectangle(0, City.GroundY + 2, 64, 2, soil, soil);
        for (var x = 1; x < 64; x += 5) d.SetPixel(x, City.GroundY + 1, grass);
    }

    private void DrawPlane(IDisplay d)
    {
        if (planeX < -Art.PlaneWidth || planeX > 64 || CurrentPhase == Phase.Crashed || CurrentPhase == Phase.Over) return;
        if (CurrentPhase == Phase.Intro) return;
        var x = (int)MathF.Round(planeX);
        var y = (int)MathF.Round(planeY);
        var occupied = Pilot is PilotMode.Hidden;
        Art.Draw(d, occupied ? Art.Plane : Art.PlaneEmpty, x, y);
        if (gearDown) Art.Draw(d, Art.Gear, x, y + Art.PlaneHeight);

        // The propeller: a blur at speed, ticking round as it slows, still once it stops.
        var prop = Color.FromArgb(200, 200, 200);
        var blade = (int)propSpin % 2;
        if (blade == 0) { d.SetPixel(x + 12, y + 1, prop); d.SetPixel(x + 12, y + 3, prop); }
        else d.SetPixel(x + 12, y + 2, prop);
    }

    private void DrawPilot(IDisplay d)
    {
        if (Pilot == PilotMode.Hidden) return;
        var x = (int)MathF.Round(pilotX) - 1;
        var y = (int)MathF.Round(pilotY);
        string[] sprite;
        switch (Pilot)
        {
            case PilotMode.Ejecting:
                sprite = Art.PilotHang;
                break;
            case PilotMode.Chute:
                var sway = (int)MathF.Round(MathF.Sin(pilotTimer * 0.08f));
                Art.Draw(d, Art.Chute, x - 2 + sway, y - 5, Art.ChutePalette);
                var line = Color.FromArgb(160, 160, 160);
                d.SetPixel(x - 1 + sway, y - 2, line);
                d.SetPixel(x + 3 + sway, y - 2, line);
                d.SetPixel(x, y - 1, line);
                d.SetPixel(x + 2, y - 1, line);
                sprite = Art.PilotHang;
                break;
            case PilotMode.Walking:
            case PilotMode.Boarding:
                sprite = pilotTimer / 4 % 2 == 0 ? Art.PilotStand : Art.PilotWalk;
                break;
            case PilotMode.Cheer:
            case PilotMode.Hop:
                sprite = pilotTimer / 6 % 2 == 0 ? Art.PilotCheer : Art.PilotStand;
                break;
            case PilotMode.Standing when CurrentPhase == Phase.Crashed:
                // Dazed: little stars round his head.
                sprite = Art.PilotStand;
                var a = pilotTimer * 0.35f;
                d.SetPixel(x + 1 + (int)MathF.Round(MathF.Cos(a) * 2), y - 1, Gold);
                d.SetPixel(x + 1 - (int)MathF.Round(MathF.Cos(a) * 2), y - 2, Color.White);
                break;
            default:
                sprite = CurrentPhase == Phase.Flying ? Art.PilotWave : Art.PilotStand;
                break;
        }
        if (Pilot == PilotMode.ClimbOut)
        {
            // Only the part above the cockpit shows.
            var visible = Math.Clamp((int)MathF.Round(planeY + 1) - y, 0, 4);
            Art.Draw(d, sprite.Take(visible).ToArray(), x, y);
            return;
        }
        Art.Draw(d, sprite, x, y, flip: pilotFacing < 0);
    }

    private void DrawHud(IDisplay d)
    {
        TinyFont.Draw(d, 0, 0, Color.White, Score.ToString());
        if (Multiplier > 1 && CurrentPhase == Phase.Flying)
            TinyFont.Draw(d, TinyFont.Width(Score.ToString()) + 3, 0, Gold, $"X{Multiplier}");

        // Planes left, from the right; then mega bombs.
        var icon = Color.FromArgb(200, 200, 215);
        var x = 60;
        for (var i = 0; i < Lives; i++, x -= 5)
        {
            d.SetPixel(x, 1, icon);
            d.DrawRectangle(x, 2, 4, 1, icon, icon);
            d.SetPixel(x + 2, 3, Art.Palette['s']);
        }
        x -= 1;
        for (var i = 0; i < Megas; i++, x -= 3)
        {
            d.SetPixel(x + 1, 1, Art.Palette['r']);
            d.DrawRectangle(x + 1, 2, 1, 2, Art.Palette['y'], Art.Palette['y']);
        }
    }

    private static void Message(IDisplay d, int y, string text, Color color)
    {
        d.DrawRectangle(0, y - 2, 64, TinyFont.CharHeight + 4, Color.Black, Color.Black);
        TinyFont.DrawCentered(d, 32, y, color, text);
    }
}
