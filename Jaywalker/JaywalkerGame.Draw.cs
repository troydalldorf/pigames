using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Jaywalker.Bits;

namespace Jaywalker;

// Effects and drawing. Rows are 4 pixels tall and count up from the bottom of the screen; columns are 4 wide.
public partial class JaywalkerGame
{
    private static Color Rgb(int rgb) => Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

    private static readonly Color Jay1 = Rgb(0x4fe0ff), Jay2 = Rgb(0xff8a3d), Cone = Rgb(0xff6a1a), Gold = Rgb(0xffd23f);
    private static readonly Color Red = Rgb(0xff4a3d), Ice = Rgb(0xbfe8ff), Paint = Rgb(0xf4f1e8), DashBlue = Rgb(0x2f7bff);
    private static readonly Color Dust = Rgb(0xcfcfd4), Purple = Rgb(0xc45bff), River1 = Rgb(0x1a4b8a), River2 = Rgb(0x3f7fc4);
    private static readonly Color Grass1 = Rgb(0x2f6b3e), Grass2 = Rgb(0x46905a), Yard1 = Rgb(0x55565e), Yard2 = Rgb(0x45464d);
    private static readonly Color Bank1 = Rgb(0xb89c63), Bank2 = Rgb(0x9a8150), Road = Rgb(0x2b2c32), RoadLine = Rgb(0x6e6f78);
    private static readonly Color Freeway = Rgb(0x1f2024), FreeLine = Rgb(0xd8d6cf), Ballast = Rgb(0x3e322b), Sleeper = Rgb(0x5c4636);
    private static readonly Color Steel = Rgb(0xa3a9b2), Log1 = Rgb(0x6e4426), Log2 = Rgb(0x9a6538), LogEnd = Rgb(0xc49a6c);
    private static readonly Color Glass = Rgb(0x9fd3ff), Headlight = Rgb(0xfff6b0), Tail = Rgb(0xff2a2a), Box = Rgb(0xe2e1dc);
    private static readonly Color BoxEdge = Rgb(0x9a9aa4), Window = Rgb(0xffe6a3), TrainDark = Rgb(0x5a121c), Shadow = Rgb(0x0a0a0c);
    private static readonly Color Signal = Rgb(0xff3b30), SignalOff = Rgb(0x5a1410), Drum = Rgb(0x7d838c), DrumLight = Rgb(0xc0c6ce);
    private static readonly Color DrumDark = Rgb(0x4d525a), Melt1 = Rgb(0xc2301a), Melt2 = Rgb(0x5a140c), Tar = Rgb(0x1a0806);
    private static readonly Color PipEmpty = Rgb(0x2b2d33);
    private static readonly Color[] Spectrum = { Red, Cone, Gold, Rgb(0x3ddc97), Jay1, DashBlue, Purple };

    private readonly Particles sparks = new(gravity: 0);
    private readonly Particles debris = new(gravity: 0.05f);
    private readonly FloatingText[] pops = { new(), new() };
    private readonly List<Ring> rings = new();
    private readonly List<Ghost> ghosts = new();
    private readonly GridDissolve dissolve = new();
    private readonly string[] bannerText = { "", "" };
    private readonly int[] bannerLeft = new int[2];
    private readonly Color[] bannerColor = { Color.White, Color.White };
    private readonly float[] light = new float[64 * 64];
    private int hitStop, shake, flash;
    private Color flashColor = Color.White;

    private class Ghost
    {
        public Ghost(int x, int y, Color color, int life)
        {
            X = x;
            Y = y;
            Color = color;
            Life = life;
        }

        public int X { get; }
        public int Y { get; }
        public Color Color { get; }
        public int Life;
    }

    // ---------- Effects ----------

    private void UpdateEffects()
    {
        sparks.Update();
        debris.Update();
        foreach (var p in pops) p.Update();
        foreach (var ring in rings) ring.Update();
        rings.RemoveAll(r => !r.Active);
        foreach (var g in ghosts) g.Life--;
        ghosts.RemoveAll(g => g.Life <= 0);
        if (shake > 0) shake--;
        if (flash > 0) flash--;
        for (var s = 0; s < 2; s++)
            if (bannerLeft[s] > 0) bannerLeft[s]--;
    }

    private void Shake(int ticks) => shake = Math.Max(shake, ticks);

    private void Flash(Color color, int ticks)
    {
        flash = Math.Max(flash, ticks);
        flashColor = color;
    }

    private void AddRing(float x, float y, Color color, Color alt, float max, float speed) =>
        rings.Add(new Ring(x, y, speed, max) { Color = color, AltColor = alt });

    private void Banner(string text, Color color, int life = 50)
    {
        BannerFor(0, text, color, life);
        BannerFor(1, text, color, life);
    }

    private void BannerFor(int seat, string text, Color color, int life = 50)
    {
        bannerText[seat] = text;
        bannerColor[seat] = color;
        bannerLeft[seat] = life;
    }

    /// <summary>Floating text over Jay, the right way up for whoever is playing Jay.</summary>
    private void Pop(Jay j, string text, Color color)
    {
        var x = JayX(j);
        var y = JayY(j) - 9;
        if (Crossfire && j.Id == 1) pops[1].Add(text, 63 - x, 63 - JayY(j) - 9, color, 24);
        else pops[0].Add(text, x, y, color, 24);
    }

    private int RowY(float row) => (int)MathF.Round(64 - (row - cam + 1) * 4);
    private float WallY() => 64 - (wall - cam) * 4;
    private float JayX(Jay j) => j.VisualCol * 4 + 1.5f;
    private float JayY(Jay j) => RowY(j.VisualRow) + 2;
    private static Color JayColor(Jay j) => j.Id == 0 ? Jay1 : Jay2;
    private static Color Rainbow(int t) => Spectrum[(t / 2 % Spectrum.Length + Spectrum.Length) % Spectrum.Length];
    private static Color MutatorColor(string m) => m == "RUSH" ? Red : m == "REVERSE" ? Purple : Jay1;
    private static int Hash(int a, int b)
    {
        var h = a * 374761393 + b * 668265263;
        h = (h ^ (h >> 13)) * 1274126177;
        return (h ^ (h >> 16)) & 0x7fffffff;
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        var amplitude = shake > 8 ? 2 : 1;
        var ox = shake > 0 ? random.Next(-amplitude, amplitude + 1) : 0;
        var oy = shake > 0 ? random.Next(-amplitude, amplitude + 1) : 0;
        var tint = flash > 0 ? flash * 0.09f : 0;
        var dark = mutator == "BLACKOUT";
        if (dark) BuildLight();
        var lit = new FxView(display) { OffsetX = ox, OffsetY = oy, Light = dark ? light : null, Tint = flashColor, TintAmount = tint };
        var bright = new FxView(display) { OffsetX = ox, OffsetY = oy, Tint = flashColor, TintAmount = tint };

        var first = Crossfire ? 0 : (int)MathF.Floor(cam) - 1;
        var last = Crossfire ? Street.CrossfireRows - 1 : first + 17;
        for (var i = first; i <= last; i++) DrawRow(lit, i);
        for (var i = first; i <= last; i++) DrawTraffic(lit, i);
        foreach (var g in ghosts)
        {
            var c = FxView.Scale(g.Color, g.Life / 12f);
            lit.Fill(g.X, g.Y, 3, 3, c);
        }
        foreach (var j in jays) DrawJay(lit, j);
        if (!Crossfire) DrawPaver(bright);
        sparks.Draw(bright);
        debris.Draw(bright);
        foreach (var ring in rings) ring.Draw(bright);

        var seats = Crossfire ? new IDisplay[] { new FxView(display), new RotatedDisplay(display) } : new IDisplay[] { new FxView(display) };
        for (var s = 0; s < seats.Length; s++) pops[s].Draw(seats[s]);
        if (Crossfire) for (var s = 0; s < 2; s++) DrawCrossfireHud(seats[s], jays[s]);
        else DrawSoloHud(seats[0]);
    }

    private void DrawRow(FxView v, int i)
    {
        var y = RowY(i);
        if (y > 63 || y < -3) return;
        var row = street[i];
        switch (row.Kind)
        {
            case RowKind.Grass:
            case RowKind.Yard:
            case RowKind.Bank:
                var (base1, dot) = row.Kind == RowKind.Grass ? (Grass1, Grass2) : row.Kind == RowKind.Yard ? (Yard1, Yard2) : (Bank1, Bank2);
                v.Fill(0, y, 64, 4, base1);
                for (var c = 0; c < 16; c++)
                {
                    var h = Hash(i, c);
                    if (h % 4 == 0) v.SetPixel(c * 4 + h % 3, y + 1 + (h >> 4) % 2, dot);
                }
                if (row.Checkpoint) for (var x = 0; x < 64; x += 6) v.Fill(x, y, 3, 4, Paint);
                if (Crossfire && (i == 0 || i == Street.CrossfireRows - 1))
                {
                    var goal = FxView.Mix(Paint, i == 0 ? Jay2 : Jay1, 0.45f);
                    for (var x = 1; x < 64; x += 6) v.Fill(x, y, 3, 4, goal);
                }
                break;
            case RowKind.Road:
            case RowKind.Freeway:
                var free = row.Kind == RowKind.Freeway;
                v.Fill(0, y, 64, 4, free ? Freeway : Road);
                if (street[i + 1].Roadway)
                    for (var x = 2; x < 64; x += 8) v.Fill(x, y, 3, 1, free ? FreeLine : RoadLine);
                break;
            case RowKind.Rail:
                v.Fill(0, y, 64, 4, Ballast);
                for (var x = 1; x < 64; x += 3) v.Fill(x, y, 1, 4, Sleeper);
                v.Fill(0, y + 1, 64, 1, Steel);
                v.Fill(0, y + 2, 64, 1, Steel);
                if (Street.TrainComing(row))
                {
                    var on = tick / 4 % 2 == 0;
                    if (on) for (var x = 2; x < 62; x++) v.SetPixel(x, y + 3, FxView.Mix(Ballast, Signal, 0.5f));
                    v.Fill(0, y, 2, 4, on ? Signal : SignalOff);
                    v.Fill(62, y, 2, 4, on ? SignalOff : Signal);
                }
                break;
            case RowKind.River:
                v.Fill(0, y, 64, 4, River1);
                var drift = (int)(tick / 3 * row.Dir * street.Reverse);
                for (var c = 0; c < 10; c++)
                {
                    var x = ((c * 7 + i * 5 + drift) % 64 + 64) % 64;
                    v.Fill(x, y + 1 + c % 2 * 2, 2, 1, River2);
                }
                break;
        }
    }

    private void DrawTraffic(FxView v, int i)
    {
        var y = RowY(i);
        if (y > 63 || y < -3) return;
        var row = street[i];
        if (row.Vehicles.Count == 0) return;
        var s = row.Dir * street.Reverse;
        foreach (var vh in row.Vehicles)
        {
            var dir = vh.OwnVelocity != 0 ? MathF.Sign(vh.OwnVelocity) : s;
            var x = (int)MathF.Round(Street.ScreenX(vh) * 4);
            var w = vh.Length * 4;
            if (x > 63 || x + w < 0) continue;
            var front = dir > 0 ? x + w - 1 : x;
            var back = dir > 0 ? x : x + w - 1;
            var frozen = vh.Frozen > 0;
            Color Tone(Color c) => frozen ? FxView.Mix(c, Ice, 0.55f) : c;
            switch (vh.Kind)
            {
                case VehicleKind.Log:
                    v.Fill(x, y, w, 4, Tone(Log1));
                    v.Fill(x, y, w, 1, Tone(Log2));
                    v.Fill(x, y, 1, 4, Tone(LogEnd));
                    v.Fill(x + w - 1, y, 1, 4, Tone(LogEnd));
                    break;
                case VehicleKind.Train:
                    v.Fill(x, y, w, 4, Tone(vh.Color));
                    v.Fill(x, y + 3, w, 1, Tone(TrainDark));
                    for (var k = 2; k < w - 2; k += 4) v.Fill(x + k, y + 1, 2, 1, k % 40 < 2 ? Shadow : Tone(Window));
                    v.Fill(front, y + 1, 1, 2, Headlight);
                    break;
                case VehicleKind.Truck:
                    var cab = dir > 0 ? x + w - 4 : x;
                    var box = dir > 0 ? x : x + 4;
                    v.Fill(cab, y, 4, 4, Tone(vh.Color));
                    v.SetPixel(dir > 0 ? cab + 2 : cab + 1, y + 1, Glass);
                    v.SetPixel(dir > 0 ? cab + 2 : cab + 1, y + 2, Glass);
                    v.Fill(box, y, 12, 4, Tone(Box));
                    v.Fill(box, y + 3, 12, 1, Tone(BoxEdge));
                    for (var k = 1; k < 12; k += 2) v.SetPixel(box + k, y + 1, Cone);
                    v.SetPixel(front, y, Headlight);
                    v.SetPixel(front, y + 3, Headlight);
                    break;
                case VehicleKind.Rocket:
                    var body = tick / 2 % 2 == 0 ? Red : Color.White;
                    v.Fill(x, y, w, 4, body);
                    v.SetPixel(front, y + 1, Headlight);
                    v.SetPixel(front, y + 2, Headlight);
                    for (var k = 1; k <= 3; k++) v.SetPixel(back - (int)dir * k, y + 1 + (tick + k) % 2, k == 1 ? Gold : Cone);
                    break;
                default:
                    v.Fill(x, y, w, 4, Tone(vh.Color));
                    v.Fill(x, y + 3, w, 1, Tone(FxView.Scale(vh.Color, 0.65f)));
                    v.Fill(dir > 0 ? x + w - 4 : x + 2, y + 1, 2, 2, Glass);
                    v.SetPixel(front, y, Headlight);
                    v.SetPixel(front, y + 3, Headlight);
                    v.SetPixel(back, y, Tail);
                    v.SetPixel(back, y + 3, Tail);
                    break;
            }
            if (frozen && (tick + vh.Id) % 6 < 3) v.SetPixel(x + vh.Id * 3 % w, y + 1, Color.White);
        }
    }

    private void DrawJay(FxView v, Jay j)
    {
        if (j.Down || (j.Invulnerable > 0 && tick / 2 % 2 == 0)) return;
        var x = (int)MathF.Round(j.VisualCol * 4);
        var y = RowY(j.VisualRow);
        var h = j.Lift;
        var charging = j.GreenHeld && j.Charge >= 10 && tick / 2 % 2 == 0;
        var body = j.OverdriveLeft > 0 ? Rainbow(tick) : charging ? Color.White : JayColor(j);
        if (h > 0) v.Fill(x, y + 3, 3, 1, Shadow);
        if (j.Squash > 0) v.Fill(x, y + 2, 4, 2, body);
        else v.Fill(x, y + 1 - h, 3, 3, body);
        var eyeY = j.Squash > 0 ? y + 2 : y + 1 - h;
        v.SetPixel(j.Face > 0 ? x + 2 : x, eyeY, Color.White);
        v.SetPixel(j.Face > 0 ? x + 3 : x - 1, eyeY + 1, j.Id == 0 ? Cone : Jay1);
    }

    private void DrawPaver(FxView v)
    {
        var top = (int)MathF.Round(WallY());
        if (top > 68) return;
        var near = !gameOver && jays[0].R - wall < 3;
        v.Fill(0, top, 64, 64 - top, Tar);
        v.Fill(0, top, 64, 1, tick / 2 % 2 == 0 ? Gold : Cone);
        v.Fill(0, top + 1, 64, 2, Melt1);
        v.Fill(0, top + 3, 64, 3, Melt2);
        v.Fill(0, top - 5, 64, 5, Drum);
        v.Fill(0, top - 5, 64, 1, DrumLight);
        for (var x = 0; x < 64; x++)
            if ((x + tick) % 6 < 2) v.Fill(x, top - 4, 1, 4, DrumDark);
        if (near && tick / 4 % 2 == 0)
            for (var x = 0; x < 64; x += 2) v.SetPixel(x + tick / 4 % 2, top - 7, Red);
    }

    /// <summary>Blackout: dark, except round Jay, in the headlight cones, at the crossing lights and over the Paver.</summary>
    private void BuildLight()
    {
        Array.Fill(light, 0.1f);
        void Lift(int x, int y, float value)
        {
            if (x < 0 || x > 63 || y < 0 || y > 63) return;
            if (light[y * 64 + x] < value) light[y * 64 + x] = value;
        }
        foreach (var j in jays)
        {
            if (j.Down) continue;
            var cx = JayX(j);
            var cy = JayY(j);
            for (var dy = -12; dy <= 12; dy++)
            for (var dx = -12; dx <= 12; dx++)
            {
                var d = MathF.Sqrt(dx * dx + dy * dy);
                if (d < 12) Lift((int)cx + dx, (int)cy + dy, 1 - d / 12);
            }
        }
        var first = Crossfire ? 0 : (int)MathF.Floor(cam) - 1;
        var last = Crossfire ? Street.CrossfireRows - 1 : first + 17;
        for (var i = first; i <= last; i++)
        {
            var row = street[i];
            var y = RowY(i);
            if (Street.TrainComing(row))
                for (var k = 0; k < 4; k++)
                {
                    Lift(0, y + k, 1);
                    Lift(1, y + k, 1);
                    Lift(62, y + k, 1);
                    Lift(63, y + k, 1);
                }
            foreach (var vh in row.Vehicles)
            {
                if (vh.Kind == VehicleKind.Log) continue;
                var dir = vh.OwnVelocity != 0 ? MathF.Sign(vh.OwnVelocity) : row.Dir * street.Reverse;
                var x = (int)MathF.Round(Street.ScreenX(vh) * 4);
                var w = vh.Length * 4;
                for (var k = 0; k < w; k++)
                for (var r = 0; r < 4; r++)
                    Lift(x + k, y + r, 0.3f);
                var front = dir > 0 ? x + w : x - 1;
                var length = vh.Kind == VehicleKind.Train ? 24 : 14;
                for (var k = 0; k < length; k++)
                {
                    var half = 1 + k * 0.35f;
                    var value = 0.9f * (1 - k / (float)length);
                    for (var r = (int)MathF.Floor(y + 1.5f - half); r <= (int)MathF.Ceiling(y + 1.5f + half); r++)
                        Lift(front + (int)dir * k, r, value);
                }
            }
        }
        if (!Crossfire)
        {
            var top = (int)WallY();
            for (var y = Math.Max(0, top - 6); y < 64; y++)
            for (var x = 0; x < 64; x++)
                Lift(x, y, 0.7f);
        }
    }

    private static void Band(IDisplay v, int y, string text, Color color)
    {
        v.DrawRectangle(0, y - 2, 64, 9, Color.Black, Color.Black);
        TinyFont.DrawCentered(v, 32, y, color, text);
    }

    private static void Shadowed(IDisplay v, int x, int y, Color color, string text)
    {
        TinyFont.Draw(v, x + 1, y + 1, Color.Black, text);
        TinyFont.Draw(v, x, y, color, text);
    }

    private void DrawMeter(IDisplay v, Jay j, int y)
    {
        if (j.OverdriveLeft > 0)
        {
            var w = 64 * j.OverdriveLeft / OverdriveTicks;
            for (var x = 0; x < w; x++) v.SetPixel(x, y, Rainbow(tick + x / 4));
            return;
        }
        var full = j.Meter >= 1;
        var color = full ? (tick / 4 % 2 == 0 ? Gold : Color.White) : Cone;
        var width = (int)MathF.Round(64 * j.Meter);
        for (var x = 0; x < width; x++) v.SetPixel(x, y, color);
    }

    private void DrawSoloHud(IDisplay v)
    {
        var j = jays[0];
        var blink = tick % 20 < 12;
        if (gameOver)
        {
            for (var y = 0; y < 32; y++)
            for (var x = 0; x < 32; x++)
                if (dissolve.IsGone(x, y)) v.DrawRectangle(x * 2, y * 2, 2, 2, Color.Black, Color.Black);
            if (overTicks > 20)
            {
                Band(v, 16, "WRECKED", blink ? Red : Color.White);
                Band(v, 28, j.Score + " PTS", Gold);
                Band(v, 40, "ROW " + j.MaxRow, Color.White);
            }
            return;
        }
        v.DrawRectangle(0, 0, 64, 7, Color.Black, Color.Black);
        TinyFont.Draw(v, 1, 1, Paint, j.Score.ToString());
        for (var k = 0; k < j.Stomps; k++) v.DrawRectangle(31 + k * 4, 2, 2, 3, Ice, Ice);
        for (var k = 0; k < j.Lives; k++)
        {
            var x = 60 - k * 5;
            v.DrawRectangle(x, 2, 3, 3, Jay1, Jay1);
            v.SetPixel(x + 2, 2, Color.White);
        }
        if (mutator != null)
        {
            var w = 64 * mutatorLeft / MutatorTicks;
            for (var x = 0; x < w; x++) v.SetPixel(x, 7, MutatorColor(mutator));
        }
        if (j.Combo > 1) Shadowed(v, 1, 9, Gold, "X" + j.Combo);
        DrawMeter(v, j, 63);
        if (introLeft > 0) Band(v, 28, introLeft > 15 ? "READY" : "GO!", introLeft > 15 ? Color.White : Gold);
        else if (bannerLeft[0] > 0 && !(bannerLeft[0] > 40 && tick / 2 % 2 == 0)) Band(v, 26, bannerText[0], bannerColor[0]);
    }

    /// <summary>One seat's HUD, in that seat's own coordinates: their kerb is at the bottom.</summary>
    private void DrawCrossfireHud(IDisplay v, Jay j)
    {
        DrawMeter(v, j, 63);
        for (var k = 0; k < CrossingsToWin; k++)
        {
            var c = k < j.Crossings ? JayColor(j) : PipEmpty;
            v.DrawRectangle(51 + k * 4, 60, 3, 2, c, c);
        }
        if (j.Stomps > 0) v.DrawRectangle(46, 60, 2, 2, Ice, Ice);
        if (j.Combo > 1) Shadowed(v, 1, 54, Gold, "X" + j.Combo);
        var seat = j.Id;
        if (introLeft > 0)
        {
            var text = introLeft > 15
                ? jays[0].Crossings == CrossingsToWin - 1 && jays[1].Crossings == CrossingsToWin - 1 ? "DECIDER" : "ROUND " + (round + 1)
                : "GO!";
            Band(v, 38, text, introLeft > 15 ? Color.White : Gold);
        }
        else if (bannerLeft[seat] > 0 && !(bannerLeft[seat] > 40 && tick / 2 % 2 == 0)) Band(v, 38, bannerText[seat], bannerColor[seat]);
    }
}
