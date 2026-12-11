using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace Sunstrike.Bits;

/// <summary>A 64×64 frame in memory, so the view can blend (clouds, smoke, flashes) and shake it before it goes to the panel.</summary>
public sealed class Canvas : IDisplay
{
    public readonly Color[] Px = new Color[64 * 64];
    public int Width => 64;
    public int Height => 64;
    public void Clear() => Array.Fill(Px, Color.Black);
    public void Update(int? frameIntervalMs) { }

    public void SetPixel(int x, int y, Color color)
    {
        if ((uint)x < 64 && (uint)y < 64) Px[y * 64 + x] = color;
    }

    public Color Get(int x, int y) => (uint)x < 64 && (uint)y < 64 ? Px[y * 64 + x] : Color.Black;

    public void Blend(int x, int y, Color color, float a)
    {
        if ((uint)x >= 64 || (uint)y >= 64) return;
        Px[y * 64 + x] = View.Mix(Px[y * 64 + x], color, a);
    }

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy;
        for (var n = 0; n < 200; n++)
        {
            SetPixel(x0, y0, color);
            if (x0 == x1 && y0 == y1) break;
            var e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        for (var j = -radius; j <= radius; j++)
        for (var i = -radius; i <= radius; i++)
            if (i * i + j * j <= radius * radius + radius) SetPixel(x + i, y + j, fillColor ?? color);
    }

    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        for (var j = 0; j < height; j++)
        for (var i = 0; i < width; i++)
        {
            var edge = i == 0 || j == 0 || i == width - 1 || j == height - 1;
            if (edge) SetPixel(x + i, y + j, color);
            else if (fillColor != null) SetPixel(x + i, y + j, fillColor.Value);
        }
    }
}

/// <summary>
/// Draws Sunstrike: a sunset sky and sea worked out pixel by pixel from the camera's height and roll
/// (the carrier's deck is painted onto the sea the same way, so it's in true perspective), then every
/// aircraft, boat, rock, cloud, shot and spark back to front, the jet, and the HUD. Also keeps the
/// purely visual effects: explosions, smoke, flashes, shake and banners.
/// </summary>
public sealed class View
{
    private enum PKind { Spark, Smoke, Blast, Debris, Spray, Glow }

    private sealed class P
    {
        public PKind Kind;
        public float X, Y, Z, Vx, Vy, Vz, Size;
        public int Life, Max;
        public Color Color;
    }

    private sealed class Word
    {
        public float X, Y, Z;
        public string Text = "";
        public int Life;
        public Color Color;
    }

    private sealed class Flake
    {
        public float X, Y, Vx, Vy;
        public int Life, Max;
        public Color Color;
    }

    public static readonly Color White = Art.Rgb(255, 255, 255);
    private static readonly Color Ink = Art.Rgb(14, 8, 24);
    private static readonly Color Gold = Art.Rgb(255, 206, 92);
    private static readonly Color Hot = Art.Rgb(255, 92, 60);
    private static readonly Color LockRed = Art.Rgb(255, 70, 60);
    private static readonly Color Green = Art.Rgb(120, 255, 160);
    private static readonly Color EnemyDot = Art.Rgb(70, 230, 255), BoatDot = Art.Rgb(255, 170, 60);
    private static readonly Color Haze = Art.Rgb(150, 70, 66);
    private static readonly Color SeaA = Art.Rgb(10, 14, 40), SeaB = Art.Rgb(20, 30, 70), SeaMid = Art.Rgb(15, 22, 55), SeaHaze = Art.Rgb(96, 48, 70);
    private static readonly Color Glint = Art.Rgb(255, 160, 72);
    private static readonly Color IslandInk = Art.Rgb(58, 26, 58);
    private static readonly Color SunTop = Art.Rgb(255, 228, 140), SunLow = Art.Rgb(255, 128, 64), SunGlow = Art.Rgb(255, 130, 70);
    private static readonly Color Hull = Art.Rgb(36, 36, 46), Deck = Art.Rgb(66, 68, 78), Foam = Art.Rgb(150, 150, 180);
    private static readonly Color CloudLit = Art.Rgb(214, 150, 160), CloudShade = Art.Rgb(110, 70, 112);

    private static readonly (float T, Color C)[] SkyStops =
    {
        (0, Art.Rgb(176, 78, 50)), (0.1f, Art.Rgb(128, 48, 60)), (0.35f, Art.Rgb(60, 22, 60)), (0.7f, Art.Rgb(26, 11, 44)), (1, Art.Rgb(9, 5, 24)),
    };

    /// <summary>How much the sky and sea are dimmed, so aircraft stand out (and full frames stay easy on the supply).</summary>
    private const float WorldDim = 0.22f;

    private const float SunPx = -15, SunPy = -4.5f, SunR = 5;

    private readonly Random random;
    private readonly List<P> parts = new();
    private readonly List<Word> words = new();
    private readonly List<Flake> flakes = new();
    private readonly List<(Thing Thing, int Age)> pings = new();
    public readonly Canvas Frame = new();

    private int shake, flash, cloudWash, muzzle, banner, bannerMax, tick;
    private Color flashColor = White;
    private string bannerTop = "", bannerBottom = "";
    private Color bannerColor = Gold;
    private bool bannerBlink;
    private Stage lastStage = (Stage)(-1);

    public View(Random random) => this.random = random;

    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    private static uint Hash(int a, int b, int c = 0)
    {
        var h = (uint)(a * 73856093 ^ b * 19349663 ^ c * 83492791);
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }

    private float Rand(float a, float b) => a + (float)random.NextDouble() * (b - a);

    public void Banner(string top, string bottom, int ticks, Color color, bool blink = false)
    {
        bannerTop = top;
        bannerBottom = bottom;
        banner = bannerMax = ticks;
        bannerColor = color;
        bannerBlink = blink;
    }

    // ---------- Effects, a tick at a time ----------

    public void Tick(Flight f, List<FlightEvent> events)
    {
        tick++;
        if (f.Stage != lastStage)
        {
            OnStage(f);
            lastStage = f.Stage;
        }
        if (f.Stage == Stage.Intro && f.StageTick == 100) Banner("RED GUNS", "GREEN MISSILES", 60, Gold);
        if (f.Stage == Stage.Intro && f.StageTick == 160) Banner("BLUE ROLL", "DODGES MISSILES", 50, Gold);
        foreach (var e in events) OnEvent(f, e);

        foreach (var m in f.PlayerMissiles) AddP(PKind.Smoke, m.X, m.Y, m.Z, 0, 0.01f, 0, Art.Rgb(150, 140, 160), 26, 0.4f);
        if (tick % 2 == 0)
            foreach (var s in f.EnemyShots.Where(s => s.Missile))
                AddP(PKind.Smoke, s.X, s.Y, s.Z + 0.5f, 0, 0.01f, 0, Art.Rgb(120, 110, 130), 22, 0.35f);
        foreach (var b in f.Things.Where(t => t.Kind == Kind.Bomber && t.Dying >= 0 && tick % 2 == 0))
            AddP(PKind.Smoke, b.X + Rand(-8, 8), b.Y, b.Z, 0, 0.02f, b.Vz * 0.8f, Art.Rgb(70, 50, 60), 40, 1.2f);

        foreach (var p in parts)
        {
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Z += p.Vz;
            if (p.Kind is PKind.Debris or PKind.Spray) p.Vy -= 0.025f;
            if (p.Kind == PKind.Spark) { p.Vx *= 0.94f; p.Vy *= 0.94f; }
            if (p.Kind == PKind.Smoke) p.Size += 0.03f;
            p.Life--;
        }
        parts.RemoveAll(p => p.Life <= 0 || p.Z < f.T - 2 || p.Kind is PKind.Spray or PKind.Debris && p.Y < -0.5f);
        foreach (var w in words) { w.Life--; w.Y += 0.06f; }
        words.RemoveAll(w => w.Life <= 0);
        foreach (var fl in flakes) { fl.X += fl.Vx; fl.Y += fl.Vy; fl.Vy += 0.04f; fl.Life--; }
        flakes.RemoveAll(fl => fl.Life <= 0);
        for (var i = 0; i < pings.Count; i++) pings[i] = (pings[i].Thing, pings[i].Age + 1);
        pings.RemoveAll(p => p.Age > 12);

        if (shake > 0) shake--;
        if (flash > 0) flash--;
        if (cloudWash > 0) cloudWash--;
        if (muzzle > 0) muzzle--;
        if (banner > 0) banner--;

        if (f.Stage == Stage.Deck && f.StageTick == 150 && f.Grade != "WAVE OFF") Banner("MISSION", "COMPLETE", 270, Gold);
        if (f.Stage == Stage.Deck && f.StageTick == 150 && f.Grade == "WAVE OFF") Banner("MISSION", "COMPLETE", 180, Gold);
    }

    private void OnStage(Flight f)
    {
        switch (f.Stage)
        {
            case Stage.Intro: Banner("SUNSET", "STRAIT", 100, Gold); break;
            case Stage.WavesA:
            case Stage.WavesB: Banner("ENGAGE", "", 70, Hot); break;
            case Stage.Tanker: Banner("TANKER", "REFUEL", 200, Green); break;
            case Stage.Boss: Banner("WARNING", "BOMBER", 180, Hot, blink: true); break;
            case Stage.Approach: Banner("LAND ON", "CARRIER", 200, Gold); break;
            case Stage.Lost: Banner("SHOT", "DOWN", 200, Hot); break;
        }
    }

    private void OnEvent(Flight f, FlightEvent e)
    {
        switch (e.Kind)
        {
            case Ev.Kill:
                Explosion(e.X, e.Y, e.Z, 1, f.Speed * 0.5f);
                Say("+100", e, White);
                shake = Math.Max(shake, 3);
                break;
            case Ev.BoatKill:
                Explosion(e.X, e.Y + 1, e.Z, 1.3f, 0.3f);
                for (var i = 0; i < 14; i++) AddP(PKind.Spray, e.X + Rand(-3, 3), 0.5f, e.Z + Rand(-2, 2), Rand(-0.25f, 0.25f), Rand(0.3f, 0.7f), Rand(-0.1f, 0.1f), Foam, 40, 0.3f);
                Say("+200", e, White);
                shake = Math.Max(shake, 4);
                break;
            case Ev.Damage:
                for (var i = 0; i < 6; i++) AddP(PKind.Spark, e.X + Rand(-1, 1), e.Y + Rand(-1, 1), e.Z, Rand(-0.4f, 0.4f), Rand(-0.4f, 0.4f), f.Speed * 0.5f, Gold, 10, 0.3f);
                break;
            case Ev.ShotDown:
                Explosion(e.X, e.Y, e.Z, 0.5f, f.Speed * 0.3f);
                Say("+50", e, White);
                break;
            case Ev.BossBlast:
                Explosion(e.X, e.Y, e.Z, 1.8f, f.Speed * 0.8f);
                shake = Math.Max(shake, 4);
                flash = Math.Max(flash, 2);
                flashColor = SunGlow;
                break;
            case Ev.BossDown:
                for (var k = 0; k < 4; k++) Explosion(e.X + Rand(-10, 10), e.Y + Rand(-2, 2), e.Z + Rand(-2, 2), 3, f.Speed * 0.7f);
                for (var i = 0; i < 16; i++) AddP(PKind.Debris, e.X, e.Y, e.Z, Rand(-0.8f, 0.8f), Rand(0, 0.9f), f.Speed + Rand(-0.4f, 0.4f), Art.Rgb(60, 50, 50), 90, 0.5f);
                Say("+5000", e, Gold, 90);
                shake = 16;
                flash = 7;
                flashColor = White;
                Banner("BOMBER", "DOWN", 150, Gold);
                break;
            case Ev.BossEscaped:
                Banner("BOMBER", "ESCAPED", 150, Hot);
                break;
            case Ev.PlayerHit:
                flash = 6;
                flashColor = White;
                shake = 18;
                var (jx, jy) = JetScreen(f);
                for (var i = 0; i < 40; i++)
                {
                    var a = Rand(0, MathF.PI * 2);
                    var sp = Rand(0.3f, 1.8f);
                    flakes.Add(new Flake { X = jx, Y = jy, Vx = MathF.Cos(a) * sp, Vy = MathF.Sin(a) * sp - 0.6f, Life = 20 + random.Next(25), Max = 45, Color = i % 3 == 0 ? White : i % 3 == 1 ? Gold : Hot });
                }
                break;
            case Ev.EnemyMissile:
            case Ev.Flak:
                AddP(PKind.Glow, e.X, e.Y, e.Z, 0, 0, f.Speed * 0.5f, Gold, 6, 0.8f);
                break;
            case Ev.PlayerMissile:
                AddP(PKind.Glow, e.X, e.Y, e.Z, 0, 0, f.Speed, White, 5, 0.6f);
                break;
            case Ev.Locked:
                var t = f.Things.FirstOrDefault(o => o.Locked && MathF.Abs(o.X - e.X) < 0.01f && MathF.Abs(o.Z - e.Z) < 0.01f);
                if (t != null) pings.Add((t, 0));
                break;
            case Ev.Refuel:
                AddP(PKind.Spark, e.X + Rand(-0.3f, 0.3f), e.Y, e.Z, Rand(-0.1f, 0.1f), -0.15f, f.Speed, Green, 14, 0.3f);
                break;
            case Ev.Touchdown:
                shake = 9;
                flash = 3;
                flashColor = White;
                Banner(e.Value == 10000 ? "PERFECT" : e.Value == 5000 ? "GOOD" : "ROUGH", $"+{e.Value}", 140, Gold);
                break;
            case Ev.WaveOff:
                Banner("WAVE", "OFF", 140, Hot, blink: true);
                break;
            case Ev.HookSpark:
                for (var i = 0; i < 3; i++) AddP(PKind.Spark, e.X + Rand(-0.5f, 0.5f), e.Y, e.Z, Rand(-0.3f, 0.3f), Rand(0.05f, 0.3f), f.Speed * Rand(0.2f, 0.9f), i == 0 ? White : Gold, 16, 0.3f);
                break;
            case Ev.Cloud:
                cloudWash = 14;
                break;
            case Ev.Gun:
                muzzle = 2;
                break;
        }
    }

    private void Say(string text, FlightEvent e, Color color, int life = 32) =>
        words.Add(new Word { X = e.X, Y = e.Y + 2, Z = e.Z, Text = text, Life = life, Color = color });

    private void AddP(PKind kind, float x, float y, float z, float vx, float vy, float vz, Color color, int life, float size)
    {
        if (parts.Count < 700) parts.Add(new P { Kind = kind, X = x, Y = y, Z = z, Vx = vx, Vy = vy, Vz = vz, Color = color, Life = life, Max = life, Size = size });
    }

    private void Explosion(float x, float y, float z, float scale, float vz)
    {
        AddP(PKind.Blast, x, y, z, 0, 0, vz, White, 24, 2.6f * scale);
        AddP(PKind.Blast, x + Rand(-1, 1) * scale, y + Rand(-1, 1) * scale, z, 0, 0.02f, vz, White, 18, 1.8f * scale);
        for (var i = 0; i < 14 * scale; i++)
            AddP(PKind.Spark, x, y, z, Rand(-0.6f, 0.6f) * scale, Rand(-0.6f, 0.6f) * scale, vz + Rand(-0.5f, 0.5f), Gold, 14 + random.Next(14), 0.3f);
        for (var i = 0; i < 5 * scale; i++)
            AddP(PKind.Debris, x, y, z, Rand(-0.4f, 0.4f), Rand(0, 0.5f), vz + Rand(-0.2f, 0.2f), Art.Rgb(54, 40, 44), 50, 0.4f);
        for (var i = 0; i < 4 * scale; i++)
            AddP(PKind.Smoke, x + Rand(-1, 1), y + Rand(-1, 1), z, Rand(-0.05f, 0.05f), 0.03f, vz * 0.9f, Art.Rgb(84, 60, 70), 50, 1f * scale);
    }

    // ---------- Drawing ----------

    public (float X, float Y) JetScreen(Flight f)
    {
        var x = 32 + f.Vx * 7;
        var y = 50 - f.Va * 7;
        if (f.Down > 0) y += (Flight.DownTicks - f.Down) * 0.3f;
        if (f.Stage == Stage.Deck && f.Grade != "WAVE OFF") y += Math.Min(4, f.StageTick * 0.2f);
        return (x, y);
    }

    public void Draw(IDisplay display, Flight f)
    {
        var c = Frame;
        DrawWorld(c, f);
        DrawThings(c, f);
        DrawJet(c, f);
        foreach (var fl in flakes) c.Blend((int)fl.X, (int)fl.Y, fl.Color, fl.Life / (float)fl.Max + 0.3f);
        DrawHud(c, f);

        if (cloudWash > 0)
            for (var i = 0; i < c.Px.Length; i++) c.Px[i] = Mix(c.Px[i], Art.Rgb(220, 190, 200), cloudWash / 14f * 0.7f);
        if (flash > 0)
            for (var i = 0; i < c.Px.Length; i++) c.Px[i] = Mix(c.Px[i], flashColor, flash / 8f);

        int ox = 0, oy = 0;
        if (shake > 0)
        {
            var a = shake > 8 ? 2 : 1;
            ox = random.Next(-a, a + 1);
            oy = random.Next(-a, a + 1);
        }
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            int sx = x - ox, sy = y - oy;
            var col = (uint)sx < 64 && (uint)sy < 64 ? c.Px[sy * 64 + sx] : Color.Black;
            display.SetPixel(x, y, col);
        }
    }

    private static Color SkyAt(float t)
    {
        for (var i = 1; i < SkyStops.Length; i++)
            if (t <= SkyStops[i].T)
                return Mix(SkyStops[i - 1].C, SkyStops[i].C, (t - SkyStops[i - 1].T) / (SkyStops[i].T - SkyStops[i - 1].T));
        return SkyStops[^1].C;
    }

    private void DrawWorld(Canvas c, Flight f)
    {
        var r = f.CameraRoll;
        float cs = MathF.Cos(r), sn = MathF.Sin(r), hy = f.HorizonY;
        var glintTick = tick / 5;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            float dx = x + 0.5f - 32, dy = y + 0.5f - hy;
            var px = dx * cs - dy * sn;
            var py = dx * sn + dy * cs;
            Color col;
            if (py > 0.35f)
            {
                var dz = f.Alt * Flight.F / py;
                var wx = f.X + px * dz / Flight.F;
                var wz = f.T + dz;
                // Swell bands rushing in, fading out with distance before they shimmer, and whitecaps up close
                // that slide sideways as the jet turns.
                var band = (int)MathF.Floor(wz / 7) & 1;
                col = Mix(SeaMid, band == 0 ? SeaA : SeaB, Math.Clamp(1 - dz / 160, 0, 1));
                if (dz < 110 && Hash((int)MathF.Floor(wx / 2.5f), (int)MathF.Floor(wz / 2.5f)) % 100 < 4)
                    col = Mix(col, Foam, 0.4f * (1 - dz / 110));
                if (MathF.Abs(px - SunPx) < 0.8f + py * 0.22f && Hash((int)MathF.Floor(wx * 1.5f), (int)MathF.Floor(wz / 2), glintTick) % 100 < 12)
                    col = Mix(col, Glint, 0.7f - Math.Min(0.45f, py * 0.02f));
                if (f.CarrierOn) col = CarrierPixel(f, wx, wz, col);
                col = Mix(col, SeaHaze, MathF.Pow(Math.Min(1, dz / 420), 1.3f) * 0.8f);
            }
            else
            {
                var e = -py;
                col = SkyAt(Math.Clamp(e / 36, 0, 1));
                var d = MathF.Sqrt((px - SunPx) * (px - SunPx) + (py - SunPy) * (py - SunPy));
                if (d < SunR && !(py > SunPy + 0.6f && ((int)MathF.Floor(py * 1.3f + 40)) % 2 == 0))
                    col = Mix(SunTop, SunLow, Math.Clamp((py - SunPy + SunR) / (SunR * 2), 0, 1));
                else if (d < 17) col = Mix(col, SunGlow, (1 - d / 17) * (1 - d / 17) * 0.6f);
                var u = px + f.X * 0.25f;
                var ridge = 1.6f + 1.8f * MathF.Sin(u * 0.11f) + 1.2f * MathF.Sin(u * 0.27f + 1.3f) + 0.8f * MathF.Sin(u * 0.05f + 4);
                if (ridge > 0 && e < ridge) col = Mix(IslandInk, Haze, 0.25f);
                if (e > 22 && Hash((int)MathF.Floor(px + f.X * 0.05f), (int)MathF.Floor(py)) % 173 == 0) col = Mix(col, Art.Rgb(190, 180, 220), 0.6f);
            }
            c.Px[y * 64 + x] = Mix(col, Art.Rgb(0, 0, 0), WorldDim);
        }
    }

    private Color CarrierPixel(Flight f, float wx, float wz, Color sea)
    {
        var lx = wx - f.CarrierX;
        var lz = wz - f.CarrierZ;
        var ax = MathF.Abs(lx);
        if (lz < -2 && lz > -90 && ax < 1.6f + -lz * 0.05f)
            return Hash((int)MathF.Floor(wx * 2), (int)MathF.Floor(wz), tick / 8) % 100 < 45 ? Mix(sea, Foam, 0.55f) : sea;
        if (lz < -2 || lz > Flight.DeckLen + 2 || ax > Flight.DeckHalf + 1.6f) return sea;
        if (ax > Flight.DeckHalf || lz < 0 || lz > Flight.DeckLen) return Hull;
        // Deck: a dashed centre line, landing marks near the stern, edge lights that chase toward the bow.
        if (ax < 0.35f && ((int)MathF.Floor(lz / 3)) % 2 == 0) return Art.Rgb(220, 220, 220);
        if (lz is > 3 and < 10 && ax is > 2f and < 4.5f) return Art.Rgb(200, 200, 210);
        if (ax > Flight.DeckHalf - 0.55f && ((int)MathF.Floor(lz)) % 4 == 0)
            return ((int)MathF.Floor(lz / 4) - tick / 4) % 6 == 0 ? Art.Rgb(255, 230, 120) : Art.Rgb(255, 150, 40);
        return Deck;
    }

    private void DrawThings(Canvas c, Flight f)
    {
        var items = new List<(float Dz, Action Draw)>();
        foreach (var t in f.Things)
        {
            var dz = t.Z - f.T;
            if (dz < 0.8f || dz > 400) continue;
            items.Add((dz, () => DrawThing(c, f, t)));
        }
        foreach (var p in parts)
        {
            var dz = p.Z - f.T;
            if (dz < 0.8f) continue;
            items.Add((dz, () => DrawPart(c, f, p)));
        }
        foreach (var b in f.Bullets)
            items.Add((b.Z - f.T, () =>
            {
                if (!f.Project(b.X, b.Y, b.Z, out var x0, out var y0, out var bdz) || bdz < 4) return;
                if (f.Project(b.X, b.Y, b.Z - 3, out var x1, out var y1, out var tdz) && tdz > 3) c.DrawLine((int)x1, (int)y1, (int)x0, (int)y0, Art.Rgb(255, 214, 120));
                c.SetPixel((int)x0, (int)y0, Art.Rgb(255, 250, 220));
            }));
        foreach (var m in f.PlayerMissiles)
            items.Add((m.Z - f.T, () =>
            {
                if (f.Project(m.X, m.Y, m.Z, out var x, out var y, out _)) c.SetPixel((int)x, (int)y, White);
            }));
        foreach (var s in f.EnemyShots)
            items.Add((s.Z - f.T, () =>
            {
                if (!f.Project(s.X, s.Y, s.Z, out var x, out var y, out var dz)) return;
                var rad = (s.Missile ? 0.7f : 0.5f) * Flight.F / dz;
                var core = s.Missile ? (tick % 6 < 3 ? White : LockRed) : Art.Rgb(255, 240, 170);
                if (rad < 1.2f) c.SetPixel((int)x, (int)y, core);
                else
                {
                    c.DrawCircle((int)x, (int)y, (int)Math.Min(3, rad), s.Missile ? LockRed : Art.Rgb(255, 120, 40));
                    c.SetPixel((int)x, (int)y, core);
                }
            }));
        if (f.CarrierOn)
        {
            // Beacons at the stern corners, bright enough to find the carrier from far out.
            var on = tick % 24 < 14;
            foreach (var side in new[] { -1, 1 })
                items.Add((f.CarrierZ - f.T, () =>
                {
                    if (!f.Project(f.CarrierX + side * Flight.DeckHalf, 0.4f, f.CarrierZ, out var x, out var y, out var dz)) return;
                    var col = on ? Art.Rgb(140, 255, 170) : Art.Rgb(40, 110, 70);
                    c.SetPixel((int)x, (int)y, col);
                    if (dz < 60 && on) c.SetPixel((int)x, (int)y - 1, col);
                }));
        }
        foreach (var w in words)
            items.Add((w.Z - f.T, () =>
            {
                if (!f.Project(w.X, w.Y, w.Z, out var x, out var y, out _)) return;
                var col = w.Life < 8 && w.Life % 2 == 0 ? Mix(w.Color, Ink, 0.5f) : w.Color;
                Outlined(c, (int)x - TinyFont.Width(w.Text) / 2, (int)y - 6, col, w.Text);
            }));
        items.Sort((a, b) => b.Dz.CompareTo(a.Dz));
        foreach (var (_, draw) in items) draw();
    }

    private void DrawThing(Canvas c, Flight f, Thing t)
    {
        var roll = -f.CameraRoll;
        switch (t.Kind)
        {
            case Kind.Fighter:
            case Kind.Crosser:
                Place(c, f, Art.Fighter, t.X, t.Y, t.Z, t.Width, roll + t.Bank, EnemyDot, marker: true);
                break;
            case Kind.Chaser:
                Place(c, f, Art.Chaser, t.X, t.Y, t.Z, t.Width, roll + t.Bank, EnemyDot, marker: true);
                break;
            case Kind.Boat:
                Place(c, f, Art.Boat, t.X, t.Y, t.Z, t.Width, roll, BoatDot, onSea: true, marker: true);
                break;
            case Kind.Bomber:
                Place(c, f, Art.Bomber, t.X, t.Y, t.Z, t.Width, roll + t.Bank * 0.3f + (t.Dying >= 0 ? (100 - t.Dying) * 0.004f : 0), EnemyDot,
                    flash: t.Dying >= 0 && tick % 4 < 2, marker: true);
                break;
            case Kind.Tanker:
                Place(c, f, Art.Tanker, t.X, t.Y, t.Z, t.Width, roll, Art.Rgb(176, 182, 196));
                break;
            case Kind.Rock:
                var sprite = t.Variant == 9 ? Art.Island : Art.Rocks[t.Variant % Art.Rocks.Length];
                Place(c, f, sprite, t.X, t.Y, t.Z, t.Width, roll, Art.Rgb(44, 28, 50), onSea: true);
                break;
            case Kind.Cloud:
                DrawCloud(c, f, t);
                break;
        }
    }

    private void DrawCloud(Canvas c, Flight f, Thing t)
    {
        var w = t.Width;
        Span<(float X, float Y, float R)> puffs = stackalloc (float, float, float)[]
        {
            (-0.3f * w, 0, 0.26f * w), (0, 0.12f * w, 0.3f * w), (0.3f * w, 0.02f * w, 0.24f * w), (0.1f * w, -0.05f * w, 0.25f * w),
        };
        foreach (var (ox, oy, rr) in puffs)
        {
            if (!f.Project(t.X + ox, t.Y + oy, t.Z, out var sx, out var sy, out var dz)) continue;
            var pr = rr * Flight.F / dz;
            if (pr < 0.6f) continue;
            var ir = (int)MathF.Ceiling(pr);
            for (var j = -ir; j <= ir; j++)
            for (var i = -ir; i <= ir; i++)
            {
                var d2 = (i * i + j * j) / (pr * pr);
                if (d2 > 1) continue;
                var shade = Mix(CloudLit, CloudShade, Math.Clamp((j / pr + 1) / 2, 0, 1));
                c.Blend((int)(sx + i), (int)(sy + j), shade, 0.26f * (1 - d2 * 0.5f) * Math.Min(1, 1.2f - dz / 260));
            }
        }
    }

    /// <summary>
    /// A sprite at a world position, sized by distance and turned by the camera's roll. Enemies
    /// (<paramref name="marker"/>) skip the haze, get a dark outline, and when too far off to make
    /// out they show as a bright cross instead of a speck, so they read against the sunset.
    /// </summary>
    private void Place(Canvas c, Flight f, Sprite sprite, float x, float y, float z, float width, float angle, Color dot,
        bool onSea = false, bool flash = false, bool marker = false)
    {
        var height = width * sprite.H / sprite.W;
        if (!f.Project(x, onSea ? y + height / 2 : y, z, out var sx, out var sy, out var dz)) return;
        var px = width * Flight.F / dz;
        if (marker && px < 4.5f)
        {
            int ix = (int)sx, iy = (int)sy;
            foreach (var (ox, oy) in new[] { (0, 0), (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1) })
                c.SetPixel(ix + ox, iy + oy, Ink);
            foreach (var (ox, oy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) c.SetPixel(ix + ox, iy + oy, dot);
            c.SetPixel(ix, iy, Mix(dot, White, 0.6f));
            return;
        }
        if (px < 1.8f)
        {
            var fog = Math.Min(0.8f, dz / 400);
            c.SetPixel((int)sx, (int)sy, Mix(dot, Haze, fog));
            return;
        }
        DrawSprite(c, sprite, sx, sy, px / sprite.W, angle, marker ? 0 : Math.Min(0.75f, MathF.Pow(dz / 360, 1.5f)), flash, outline: marker);
    }

    private void DrawSprite(Canvas c, Sprite sp, float cx, float cy, float scale, float angle, float fog, bool flash, bool outline = false)
    {
        float cs = MathF.Cos(angle), sn = MathF.Sin(angle);
        var half = MathF.Sqrt(sp.W * sp.W + sp.H * sp.H) * scale / 2 + 2;
        int x0 = Math.Max(0, (int)MathF.Floor(cx - half)), x1 = Math.Min(63, (int)MathF.Ceiling(cx + half));
        int y0 = Math.Max(0, (int)MathF.Floor(cy - half)), y1 = Math.Min(63, (int)MathF.Ceiling(cy + half));
        if (x1 < x0 || y1 < y0) return;
        int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
        var cover = new int[bw * bh];
        for (var ty = y0; ty <= y1; ty++)
        for (var tx = x0; tx <= x1; tx++)
        {
            float ox = tx + 0.5f - cx, oy = ty + 0.5f - cy;
            var sx = (ox * cs + oy * sn) / scale + sp.W / 2f;
            var sy = (-ox * sn + oy * cs) / scale + sp.H / 2f;
            if (sx < 0 || sy < 0 || sx >= sp.W || sy >= sp.H) continue;
            var i = (int)sy * sp.W + (int)sx;
            if (sp.Pixels[i] != null) cover[(ty - y0) * bw + tx - x0] = i + 1;
        }
        if (outline)
            for (var by = 0; by < bh; by++)
            for (var bx = 0; bx < bw; bx++)
            {
                if (cover[by * bw + bx] != 0) continue;
                var edge = bx > 0 && cover[by * bw + bx - 1] != 0 || bx < bw - 1 && cover[by * bw + bx + 1] != 0 ||
                           by > 0 && cover[(by - 1) * bw + bx] != 0 || by < bh - 1 && cover[(by + 1) * bw + bx] != 0;
                if (edge) c.Px[(by + y0) * 64 + bx + x0] = Mix(c.Px[(by + y0) * 64 + bx + x0], Ink, 0.85f);
            }
        for (var by = 0; by < bh; by++)
        for (var bx = 0; bx < bw; bx++)
        {
            var k = cover[by * bw + bx];
            if (k == 0) continue;
            var i = k - 1;
            var code = sp.Codes[i];
            var v = sp.Pixels[i]!.Value;
            if (code == 'f') v = tick % 4 < 2 ? Art.Rgb(255, 150, 40) : Art.Rgb(255, 100, 30);
            else if (code == 'F') v = tick % 4 < 2 ? Art.Rgb(255, 232, 130) : Art.Rgb(255, 170, 60);
            else if (code == 'B') v = tick % 30 < 15 ? v : Mix(v, Ink, 0.7f);
            if (flash) v = Mix(v, Art.Rgb(255, 200, 120), 0.5f);
            c.Px[(by + y0) * 64 + bx + x0] = Mix(v, Haze, fog);
        }
    }

    private void DrawPart(Canvas c, Flight f, P p)
    {
        if (!f.Project(p.X, p.Y, p.Z, out var x, out var y, out var dz)) return;
        var age = 1 - p.Life / (float)p.Max;
        switch (p.Kind)
        {
            case PKind.Spark:
                var sc = age < 0.3f ? Mix(White, p.Color, age / 0.3f) : Mix(p.Color, Hot, (age - 0.3f) / 0.7f);
                c.Blend((int)x, (int)y, sc, 1 - age * 0.6f);
                break;
            case PKind.Debris:
                c.SetPixel((int)x, (int)y, p.Color);
                break;
            case PKind.Spray:
                c.Blend((int)x, (int)y, p.Color, 0.8f - age * 0.6f);
                break;
            case PKind.Glow:
                var gr = Math.Max(0.6f, p.Size * Flight.F / dz * (1 - age));
                Disc(c, x, y, gr, p.Color, 0.8f);
                break;
            case PKind.Smoke:
                var sr = p.Size * Flight.F / dz;
                if (sr < 0.7f) c.Blend((int)x, (int)y, p.Color, 0.45f * (1 - age));
                else Disc(c, x, y, Math.Min(2.5f, sr), p.Color, 0.3f * (1 - age) * Math.Min(1, dz / 12));
                break;
            case PKind.Blast:
                var br = p.Size * (0.35f + age * 0.85f) * Flight.F / dz;
                var bc = age < 0.12f ? White : age < 0.35f ? Art.Rgb(255, 226, 110) : age < 0.6f ? Art.Rgb(255, 130, 44) : Art.Rgb(150, 44, 36);
                Disc(c, x, y, Math.Min(9, Math.Max(0.8f, br)), bc, age < 0.6f ? 0.95f : 1.4f - age * 1.3f);
                if (age < 0.5f && br > 2) Disc(c, x, y, br * 0.45f, White, 0.7f - age);
                break;
        }
    }

    private static void Disc(Canvas c, float cx, float cy, float r, Color color, float a)
    {
        if (r < 1)
        {
            c.Blend((int)cx, (int)cy, color, a);
            return;
        }
        var ir = (int)MathF.Ceiling(r);
        for (var j = -ir; j <= ir; j++)
        for (var i = -ir; i <= ir; i++)
            if (i * i + j * j <= r * r) c.Blend((int)(cx + i), (int)(cy + j), color, a);
    }

    private void DrawJet(Canvas c, Flight f)
    {
        if (f.Stage == Stage.Lost) return;
        if (f.Invuln > 0 && tick % 8 < 3) return;
        var (x, y) = JetScreen(f);
        var angle = f.Bank * 0.6f + (f.Down > 0 ? (Flight.DownTicks - f.Down) * 0.12f : 0);
        // A shadow on the deck and the sea as it gets low for the landing.
        if (f.Alt < 8)
        {
            var sy = y + 2 + f.Alt * 1.2f;
            for (var i = -6; i <= 6; i++) c.Blend((int)(x + i), (int)sy, Ink, 0.45f);
        }
        DrawSprite(c, Art.Jet, x, y, 1, angle, 0, false);
        if (muzzle > 0)
        {
            c.SetPixel((int)x - 2, (int)y - 4, Art.Rgb(255, 240, 160));
            c.SetPixel((int)x + 2, (int)y - 4, Art.Rgb(255, 240, 160));
        }
        if (f.Down > 0 && tick % 3 == 0)
            flakes.Add(new Flake { X = x + Rand(-2, 2), Y = y, Vx = Rand(-0.3f, 0.3f), Vy = Rand(-0.8f, -0.2f), Life = 18, Max = 18, Color = tick % 2 == 0 ? Gold : Hot });
    }

    private static void Outlined(Canvas c, int x, int y, Color color, string text)
    {
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) TinyFont.Draw(c, x + dx, y + dy, Ink, text);
        TinyFont.Draw(c, x, y, color, text);
    }

    private static void Corners(Canvas c, int x, int y, int half, Color color)
    {
        for (var k = 0; k < 2; k++)
        {
            c.SetPixel(x - half + k, y - half, color); c.SetPixel(x - half, y - half + k, color);
            c.SetPixel(x + half - k, y - half, color); c.SetPixel(x + half, y - half + k, color);
            c.SetPixel(x - half + k, y + half, color); c.SetPixel(x - half, y + half - k, color);
            c.SetPixel(x + half - k, y + half, color); c.SetPixel(x + half, y + half - k, color);
        }
    }

    private void DrawHud(Canvas c, Flight f)
    {
        var blink = tick % 16 < 9;

        // Lock-on: brackets round each locked target, a ping when one locks, a dim box where the guns point.
        if (f.Flying && f.Stage is not (Stage.Approach or Stage.Intro))
        {
            var (ax, ay) = f.Aim;
            var anyLock = f.LockCount > 0;
            Corners(c, (int)ax, (int)ay, 4, anyLock && blink ? LockRed : Mix(Green, Ink, 0.35f));
            foreach (var t in f.Things)
            {
                if (!t.Locked || !f.Project(t.X, t.Y, t.Z, out var sx, out var sy, out var dz)) continue;
                var half = (int)Math.Clamp(t.Width * Flight.F / dz / 2 + 2, 3, 12);
                Corners(c, (int)sx, (int)sy, half, LockRed);
            }
            foreach (var (t, age) in pings)
                if (!t.Dead && f.Project(t.X, t.Y, t.Z, out var sx, out var sy, out _))
                    Corners(c, (int)sx, (int)sy, 3 + age, Mix(White, LockRed, age / 12f));
        }

        // Score, spare jets, missiles.
        Outlined(c, 1, 1, White, f.Score.ToString());
        for (var i = 0; i < Math.Max(0, f.Lives - 1); i++)
        {
            var x = 60 - i * 5;
            c.SetPixel(x + 1, 1, White);
            c.DrawLine(x, 2, x + 2, 2, Art.Rgb(186, 192, 208));
        }
        if (f.Stage is not (Stage.Deck or Stage.Done or Stage.Lost))
        {
            var low = f.Missiles < 5;
            var mText = $"M{f.Missiles}";
            if (!low || blink) Outlined(c, 1, 58, low ? Hot : Gold, mText);
            if (f.Flying && f.RollCool == 0) c.SetPixel(1 + TinyFont.Width(mText) + 2, 62, Art.Rgb(110, 170, 255));
            DrawRadar(c, f);
        }

        // The boss's health along the top.
        var boss = f.Bomber;
        if (boss != null && boss.Dying < 0 && !boss.Escaping && boss.Z - f.T < 200)
        {
            var w = Math.Max(0, boss.Hp) * 30 / 44;
            c.DrawRectangle(17, 8, 30, 2, Mix(Ink, Hot, 0.3f), Mix(Ink, Hot, 0.3f));
            if (w > 0) c.DrawRectangle(17, 8, w, 2, Hot, Hot);
        }

        // Incoming missile warning.
        if (f.Flying && f.EnemyShots.Any(s => s.Missile && s.Z - f.T < 90) && tick % 10 < 6 && banner == 0)
            Outlined(c, 32 - TinyFont.Width("MISSILE") / 2, 9, LockRed, "MISSILE");

        // Landing guidance: which way the deck is.
        if (f.Stage == Stage.Approach && f.StageTick > 60 && banner == 0)
        {
            var off = f.CarrierX - f.X;
            if (MathF.Abs(off) > 1.2f && blink)
            {
                if (off < 0) Outlined(c, 3, 30, Gold, "<");
                else Outlined(c, 58, 30, Gold, ">");
            }
            var text = MathF.Abs(off) <= 1.2f ? "ON LINE" : "LINE UP";
            Outlined(c, 32 - TinyFont.Width(text) / 2, 9, MathF.Abs(off) <= 1.2f ? Green : Gold, text);
        }

        // Banners and the mission tally.
        if (f.Stage is Stage.Deck or Stage.Done && f.StageTick > 150 || f.Stage == Stage.Done)
            DrawTally(c, f);
        else if (banner > 0 && !(bannerBlink && tick % 12 < 4))
        {
            var fade = banner < 12 ? banner / 12f : bannerMax - banner < 6 ? (bannerMax - banner) / 6f : 1;
            var col = Mix(Ink, bannerColor, fade);
            var y = 22;
            for (var yy = y - 2; yy < y + (bannerBottom == "" ? 7 : 14); yy++)
            for (var x = 0; x < 64; x++)
                c.Blend(x, yy, Ink, 0.55f * fade);
            TinyFont.DrawCentered(c, 32, y, col, bannerTop);
            if (bannerBottom != "") TinyFont.DrawCentered(c, 32, y + 7, Mix(Ink, White, fade), bannerBottom);
        }
    }

    /// <summary>
    /// A top-down radar in the bottom-right corner: the jet is the white dot, enemies ahead are above it
    /// and anything overtaking from behind shows below. Fighters cyan, gunboats orange, missiles red.
    /// </summary>
    private void DrawRadar(Canvas c, Flight f)
    {
        const int left = 49, top = 50, w = 14, h = 13, px = left + 7, py = top + 10;
        for (var y = top; y < top + h; y++)
        for (var x = left; x < left + w; x++)
            c.Blend(x, y, Ink, 0.7f);
        var rim = Mix(Ink, Green, 0.3f);
        for (var x = left; x < left + w; x++) { c.SetPixel(x, top, rim); }
        for (var y = top; y < top + h; y++) { c.SetPixel(left, y, rim); }
        (int X, int Y)? Spot(float wx, float wz)
        {
            var rx = px + (int)MathF.Round(Math.Clamp((wx - f.X) / 7, -6, 6));
            var ry = py - (int)MathF.Round(Math.Clamp((wz - f.T) / 18, -2, 9));
            return (rx, ry);
        }
        foreach (var t in f.Things)
        {
            if (!t.Hostile || t.Dead || t.Escaping || t.Z - f.T > 170) continue;
            var (x, y) = Spot(t.X, t.Z)!.Value;
            var col = t.Kind == Kind.Boat ? BoatDot : t.Locked && tick % 8 < 4 ? LockRed : EnemyDot;
            c.SetPixel(x, y, col);
            if (t.Kind == Kind.Bomber) { c.SetPixel(x - 1, y, col); c.SetPixel(x + 1, y, col); }
        }
        if (tick % 6 < 4)
            foreach (var s in f.EnemyShots.Where(s => s.Missile && s.Z - f.T < 170))
            {
                var (x, y) = Spot(s.X, s.Z)!.Value;
                c.SetPixel(x, y, LockRed);
            }
        if (f.Stage is Stage.Approach && tick % 12 < 8)
        {
            var (x, y) = Spot(f.CarrierX, f.CarrierZ)!.Value;
            c.SetPixel(x, y, Green);
        }
        c.SetPixel(px, py, White);
    }

    private void DrawTally(Canvas c, Flight f)
    {
        var since = f.Stage == Stage.Done ? 999 : f.StageTick - 150;
        for (var y = 10; y < 56; y++)
        for (var x = 0; x < 64; x++)
            c.Blend(x, y, Ink, 0.6f);
        TinyFont.DrawCentered(c, 32, 12, Gold, "MISSION");
        TinyFont.DrawCentered(c, 32, 18, Gold, "COMPLETE");
        var lines = new (string Label, string Value)[]
        {
            ("KILL", $"{f.KillRate}%"), ("BONUS", $"{f.KillBonus}"), ("LAND", $"{f.LandingBonus}"), ("JETS", $"{f.LivesBonus}"),
        };
        for (var i = 0; i < lines.Length; i++)
        {
            if (since < 20 + i * 25) break;
            var y = 27 + i * 6;
            TinyFont.Draw(c, 4, y, Art.Rgb(190, 170, 200), lines[i].Label);
            TinyFont.Draw(c, 60 - TinyFont.Width(lines[i].Value), y, White, lines[i].Value);
        }
        if (since >= 130) TinyFont.DrawCentered(c, 32, 52 - 1, Gold, f.Score.ToString());
    }
}
