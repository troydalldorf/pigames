using System.Drawing;
using System.Numerics;
using Core.Display;
using Core.Fonts;

namespace Sunstrike.Bits;

/// <summary>A 64×64 frame of colours: the lit scene lands here after its tone map, then the HUD goes on top.</summary>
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
            SetPixel(x + i, y + j, edge ? color : fillColor ?? color);
        }
    }
}

/// <summary>
/// Draws Sunstrike lit: the <see cref="Scene"/> works out the stage's sky and ground per pixel, then every
/// aircraft, ship, rock, cloud, shot and spark goes in back to front, shaded by the stage's key light and
/// by every fire, motor and flare near it, and the frame is bloomed and tone-mapped. The HUD goes on after,
/// crisp. Also keeps the purely visual effects: explosions and their light, smoke, flares, lightning, rain,
/// searchlight beams, fireworks, flashes, shake and banners.
/// </summary>
public sealed class View
{
    private enum PKind { Spark, Smoke, Blast, Debris, Spray, Glow, Flare, Shell, Star }

    private sealed class P
    {
        public PKind Kind;
        public float X, Y, Z, Vx, Vy, Vz, Size;
        public int Life, Max;
        public Vector3 C;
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
        public Vector3 C;
    }

    private sealed class Flash
    {
        public float X, Y, Z, I, Rad;
        public Vector3 C;
        public int Life, Max;
    }

    public static readonly Color White = Art.Rgb(255, 255, 255);
    private static readonly Color Ink = Art.Rgb(14, 8, 24);
    private static readonly Color Gold = Art.Rgb(255, 206, 92);
    private static readonly Color Hot = Art.Rgb(255, 92, 60);
    private static readonly Color LockRed = Art.Rgb(255, 70, 60);
    private static readonly Color Green = Art.Rgb(120, 255, 160);
    private static readonly Color Cyan = Art.Rgb(110, 230, 255);
    private static readonly Color EnemyDot = Art.Rgb(70, 230, 255), BoatDot = Art.Rgb(255, 170, 60);

    private static readonly Vector3 VWhite = new(1, 1, 1), VGold = new(1, 0.8f, 0.36f), VHot = new(1, 0.36f, 0.24f);
    private static readonly Vector3 Fire = new(1, 0.55f, 0.22f), MissileGlow = new(1, 0.7f, 0.4f);

    private readonly Random random;
    private readonly Scene scene = new();
    private readonly List<P> parts = new();
    private readonly List<Word> words = new();
    private readonly List<Flake> flakes = new();
    private readonly List<Flash> flashes = new();
    private readonly List<(Thing Thing, int Age)> pings = new();
    private readonly (float X, float Y, float V)[] rain = new (float, float, float)[46];
    public readonly Canvas Frame = new();

    private int shake, flash, cloudWash, muzzle, banner, bannerMax, tick, chainShow, chainTicks;
    private Vector3 flashColor = VWhite;
    private string bannerTop = "", bannerBottom = "";
    private Color bannerColor = Gold;
    private bool bannerBlink;
    private Stage lastStage = (Stage)(-1);
    private float lightning;
    private (float X, float Y)[]? bolt;
    private int boltLife;

    /// <summary>Set when lightning strikes, so the game can play the thunder; the game clears it.</summary>
    public bool Thunder;
    /// <summary>Set when a firework bursts in the finale; the game clears it.</summary>
    public bool Burst;

    public View(Random random)
    {
        this.random = random;
        for (var i = 0; i < rain.Length; i++) rain[i] = (Rand(0, 72), Rand(-8, 64), Rand(2.2f, 3.4f));
    }

    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    private static Vector3 V(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f);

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
        if (f.Stage == Stage.Intro && f.StageIndex == 0 && f.StageTick == 100) Banner("RED GUNS", "GREEN MISSILES", 60, Gold);
        if (f.Stage == Stage.Intro && f.StageIndex == 0 && f.StageTick == 160) Banner("BLUE ROLL", "DODGES MISSILES", 50, Gold);
        if (f.Stage == Stage.Intro && f.StageIndex > 0 && f.StageTick == 120) Banner($"STAGE {f.StageIndex + 1}", "ENGAGE", 70, Gold);
        foreach (var e in events) OnEvent(f, e);

        foreach (var m in f.PlayerMissiles) AddP(PKind.Smoke, m.X, m.Y, m.Z, Rand(-0.02f, 0.02f), 0.01f, 0, new Vector3(0.55f, 0.52f, 0.58f), 34, 0.45f);
        if (tick % 2 == 0)
            foreach (var s in f.EnemyShots.Where(s => s.Missile))
                AddP(PKind.Smoke, s.X, s.Y, s.Z + 0.5f, 0, 0.01f, 0, new Vector3(0.45f, 0.42f, 0.48f), 26, 0.4f);
        foreach (var b in f.Things.Where(t => t.Kind == Kind.Bomber && t.Dying >= 0 && tick % 2 == 0))
        {
            AddP(PKind.Smoke, b.X + Rand(-8, 8), b.Y, b.Z, 0, 0.02f, b.Vz * 0.8f, new Vector3(0.22f, 0.18f, 0.2f), 40, 1.2f);
            AddP(PKind.Blast, b.X + Rand(-b.Width * 0.3f, b.Width * 0.3f), b.Y + Rand(-1, 1), b.Z, 0, 0.03f, b.Vz * 0.9f, VWhite, 14, 0.9f);
        }
        if (f.Stage == Stage.Finale) Fireworks(f);

        foreach (var p in parts)
        {
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Z += p.Vz;
            if (p.Kind is PKind.Debris or PKind.Spray) p.Vy -= 0.025f;
            if (p.Kind is PKind.Spark or PKind.Star) { p.Vx *= 0.94f; p.Vy *= 0.94f; p.Vz = p.Vz * 0.94f + f.Speed * 0.06f; }
            if (p.Kind == PKind.Star) p.Vy -= 0.006f;
            if (p.Kind == PKind.Flare) p.Vy -= 0.01f;
            if (p.Kind == PKind.Smoke) p.Size += 0.03f;
            p.Life--;
        }
        foreach (var p in parts.Where(p => p.Kind == PKind.Shell && p.Life == 0).ToList()) Burst = BurstShell(p);
        parts.RemoveAll(p => p.Life <= 0 || p.Z < f.T - 2 || p.Kind is PKind.Spray or PKind.Debris && p.Y < -0.5f);
        foreach (var w in words) { w.Life--; w.Y += 0.06f; }
        words.RemoveAll(w => w.Life <= 0);
        foreach (var fl in flakes) { fl.X += fl.Vx; fl.Y += fl.Vy; fl.Vy += 0.04f; fl.Life--; }
        flakes.RemoveAll(fl => fl.Life <= 0);
        foreach (var fl in flashes) { fl.Life--; fl.Z += f.Speed * 0.5f; }
        flashes.RemoveAll(fl => fl.Life <= 0);
        for (var i = 0; i < pings.Count; i++) pings[i] = (pings[i].Thing, pings[i].Age + 1);
        pings.RemoveAll(p => p.Age > 12);

        // Weather.
        var look = Looks(f);
        if (look.Storm)
        {
            lightning *= 0.82f;
            if (boltLife > 0) boltLife--;
            if (random.NextDouble() < 0.006 || tick % 420 == 90)
            {
                var px = Rand(-28, 28);
                var pts = new List<(float, float)> { (px, -40) };
                for (var y = -40; y < 0; y += 4) pts.Add((pts[^1].Item1 + Rand(-3, 3), y + 4));
                bolt = pts.ToArray();
                boltLife = 10;
                lightning = 1;
                Thunder = true;
            }
            for (var i = 0; i < rain.Length; i++)
            {
                var (x, y, v) = rain[i];
                y += v;
                x -= v * 0.35f + f.Vx * 0.8f;
                if (y > 64) { y = -4; x = Rand(0, 80); }
                rain[i] = (x, y, v);
            }
        }
        else lightning = 0;

        if (shake > 0) shake--;
        if (flash > 0) flash--;
        if (cloudWash > 0) cloudWash--;
        if (muzzle > 0) muzzle--;
        if (banner > 0) banner--;
        if (chainTicks > 0) chainTicks--;

        if (f.Stage == Stage.Deck && f.StageTick == 150) Banner(f.LastStage ? "SORTIE" : "STAGE", "COMPLETE", f.Grade == "WAVE OFF" ? 180 : 270, Gold);
    }

    private static Look Looks(Flight f) => Bits.Look.All[f.StageIndex];

    private void OnStage(Flight f)
    {
        switch (f.Stage)
        {
            case Stage.Intro: Banner(f.Def.Top, f.Def.Bottom, 110, Gold); break;
            case Stage.WavesA:
            case Stage.WavesB: Banner("ENGAGE", "", 70, Hot); break;
            case Stage.Tanker: Banner("TANKER", "REFUEL", 200, Green); break;
            case Stage.Boss: Banner("WARNING", f.Def.BossName, 180, Hot, blink: true); break;
            case Stage.Approach: Banner("LAND ON", "CARRIER", 200, Gold); break;
            case Stage.Finale: Banner("SORTIE", "COMPLETE", 240, Gold); break;
            case Stage.Lost: Banner("SHOT", "DOWN", 200, Hot); break;
        }
    }

    private void OnEvent(Flight f, FlightEvent e)
    {
        switch (e.Kind)
        {
            case Ev.Kill:
                Explosion(e.X, e.Y, e.Z, 1, f.Speed * 0.5f);
                Say($"+{e.Value}", e, White);
                shake = Math.Max(shake, 3);
                break;
            case Ev.BoatKill:
                Explosion(e.X, e.Y + 1, e.Z, 1.3f, 0.3f);
                if (f.Def.Ground != Ground.Canyon)
                    for (var i = 0; i < 14; i++) AddP(PKind.Spray, e.X + Rand(-3, 3), 0.5f, e.Z + Rand(-2, 2), Rand(-0.25f, 0.25f), Rand(0.3f, 0.7f), Rand(-0.1f, 0.1f), new Vector3(0.6f, 0.6f, 0.72f), 40, 0.3f);
                Say($"+{e.Value}", e, White);
                shake = Math.Max(shake, 4);
                break;
            case Ev.Damage:
                for (var i = 0; i < 6; i++) AddP(PKind.Spark, e.X + Rand(-1, 1), e.Y + Rand(-1, 1), e.Z, Rand(-0.4f, 0.4f), Rand(-0.4f, 0.4f), f.Speed * 0.5f, VGold, 10, 0.3f);
                Light(e.X, e.Y, e.Z, Fire, 1.2f, 8, 6);
                break;
            case Ev.ShotDown:
                Explosion(e.X, e.Y, e.Z, 0.5f, f.Speed * 0.3f);
                Say("+50", e, White);
                break;
            case Ev.BossBlast:
                Explosion(e.X, e.Y, e.Z, 1.8f, f.Speed * 0.8f);
                shake = Math.Max(shake, 4);
                flash = Math.Max(flash, 2);
                flashColor = Fire;
                break;
            case Ev.BossDown:
                for (var k = 0; k < 5; k++) Explosion(e.X + Rand(-10, 10), e.Y + Rand(-2, 2), e.Z + Rand(-2, 2), 3, f.Speed * 0.7f);
                for (var i = 0; i < 24; i++) AddP(PKind.Debris, e.X, e.Y, e.Z, Rand(-0.8f, 0.8f), Rand(0, 0.9f), f.Speed + Rand(-0.4f, 0.4f), new Vector3(0.24f, 0.2f, 0.2f), 90, 0.5f);
                Light(e.X, e.Y, e.Z, Fire, 9, 60, 50);
                Say($"+{f.BossBonus}", e, Gold, 90);
                shake = 18;
                flash = 8;
                flashColor = VWhite;
                Banner(f.Def.BossName.Split(' ')[^1], "DOWN", 150, Gold);
                break;
            case Ev.BossEscaped:
                Banner(f.Def.BossName.Split(' ')[^1], "ESCAPED", 150, Hot);
                break;
            case Ev.PlayerHit:
                flash = 6;
                flashColor = VWhite;
                shake = 18;
                var (jx, jy) = JetScreen(f);
                for (var i = 0; i < 44; i++)
                {
                    var a = Rand(0, MathF.PI * 2);
                    var sp = Rand(0.3f, 1.8f);
                    flakes.Add(new Flake { X = jx, Y = jy, Vx = MathF.Cos(a) * sp, Vy = MathF.Sin(a) * sp - 0.6f, Life = 20 + random.Next(25), Max = 45, C = i % 3 == 0 ? VWhite * 2 : i % 3 == 1 ? VGold * 2 : VHot * 2 });
                }
                Light(f.X, f.Alt - 2, f.T + 4, Fire, 6, 30, 30);
                break;
            case Ev.EnemyMissile:
            case Ev.Flak:
                AddP(PKind.Glow, e.X, e.Y, e.Z, 0, 0, f.Speed * 0.5f, VGold * 1.5f, 6, 0.8f);
                Light(e.X, e.Y, e.Z, Fire, 1.5f, 10, 8);
                break;
            case Ev.Launch:
                AddP(PKind.Glow, e.X, e.Y, e.Z, 0, 0, 0, VWhite * 1.8f, 8, 1.2f);
                for (var i = 0; i < 4; i++) AddP(PKind.Smoke, e.X + Rand(-1, 1), e.Y, e.Z, Rand(-0.05f, 0.05f), 0.05f, 0, new Vector3(0.5f, 0.48f, 0.5f), 40, 1f);
                Light(e.X, e.Y, e.Z, Fire, 2.5f, 14, 10);
                break;
            case Ev.PlayerMissile:
                AddP(PKind.Glow, e.X, e.Y, e.Z, 0, 0, f.Speed, VWhite * 1.6f, 5, 0.6f);
                break;
            case Ev.Locked:
                var t = f.Things.FirstOrDefault(o => o.Locked && MathF.Abs(o.X - e.X) < 0.01f && MathF.Abs(o.Z - e.Z) < 0.01f);
                if (t != null) pings.Add((t, 0));
                break;
            case Ev.Refuel:
                AddP(PKind.Spark, e.X + Rand(-0.3f, 0.3f), e.Y, e.Z, Rand(-0.1f, 0.1f), -0.15f, f.Speed, new Vector3(0.5f, 1.4f, 0.6f), 14, 0.3f);
                break;
            case Ev.Touchdown:
                shake = 9;
                flash = 3;
                flashColor = VWhite;
                Banner(e.Value == 10000 ? "PERFECT" : e.Value == 5000 ? "GOOD" : "ROUGH", $"+{e.Value}", 140, Gold);
                break;
            case Ev.WaveOff:
                Banner("WAVE", "OFF", 140, Hot, blink: true);
                break;
            case Ev.HookSpark:
                for (var i = 0; i < 3; i++) AddP(PKind.Spark, e.X + Rand(-0.5f, 0.5f), e.Y, e.Z, Rand(-0.3f, 0.3f), Rand(0.05f, 0.3f), f.Speed * Rand(0.2f, 0.9f), i == 0 ? VWhite : VGold, 16, 0.3f);
                Light(e.X, 1, e.Z, Fire, 1.5f, 6, 4);
                break;
            case Ev.Cloud:
                cloudWash = 14;
                break;
            case Ev.Gun:
                muzzle = 2;
                break;
            case Ev.Roll:
                // Flares: magnesium-bright, lighting the sea as they fall away.
                for (var i = 0; i < 6; i++)
                    AddP(PKind.Flare, e.X + Rand(-0.6f, 0.6f), e.Y - 1.5f, e.Z + 3, (i % 2 == 0 ? -1 : 1) * Rand(0.15f, 0.45f), Rand(-0.05f, 0.15f), f.Speed * Rand(0.2f, 0.5f), new Vector3(2.6f, 2.2f, 1.6f), 50 + random.Next(20), 0.5f);
                break;
            case Ev.Scrape:
                for (var i = 0; i < 5; i++) AddP(PKind.Spark, e.X, e.Y + Rand(-0.5f, 0.5f), e.Z, -e.Value * Rand(0.1f, 0.5f), Rand(-0.2f, 0.4f), f.Speed * Rand(0.3f, 0.9f), VGold, 14, 0.3f);
                Light(e.X, e.Y, e.Z, Fire, 1.4f, 8, 5);
                shake = Math.Max(shake, 3);
                break;
            case Ev.ArchWarn:
                Banner("ARCH", "FLY LOW", 120, Gold, blink: true);
                break;
            case Ev.ArchPass:
                Say("+300", e, Gold, 40);
                break;
            case Ev.Spotted:
                Banner("SPOTTED", "", 70, Hot, blink: true);
                break;
            case Ev.Volley:
                Banner("FULL", "VOLLEY +500", 70, Cyan);
                break;
            case Ev.Chain:
                chainShow = e.Value;
                chainTicks = 70;
                break;
            case Ev.Victory:
                Banner("FORTRESS", "DOWN", 150, Gold);
                break;
        }
    }

    private void Say(string text, FlightEvent e, Color color, int life = 32) =>
        words.Add(new Word { X = e.X, Y = e.Y + 2, Z = e.Z, Text = text, Life = life, Color = color });

    private void AddP(PKind kind, float x, float y, float z, float vx, float vy, float vz, Vector3 color, int life, float size)
    {
        if (parts.Count < 800) parts.Add(new P { Kind = kind, X = x, Y = y, Z = z, Vx = vx, Vy = vy, Vz = vz, C = color, Life = life, Max = life, Size = size });
    }

    private void Light(float x, float y, float z, Vector3 c, float i, float rad, int life) =>
        flashes.Add(new Flash { X = x, Y = y, Z = z, C = c, I = i, Rad = rad, Life = life, Max = life });

    private void Explosion(float x, float y, float z, float scale, float vz)
    {
        AddP(PKind.Blast, x, y, z, 0, 0, vz, VWhite, 24, 2.6f * scale);
        AddP(PKind.Blast, x + Rand(-1, 1) * scale, y + Rand(-1, 1) * scale, z, 0, 0.02f, vz, VWhite, 18, 1.8f * scale);
        for (var i = 0; i < 16 * scale; i++)
            AddP(PKind.Spark, x, y, z, Rand(-0.6f, 0.6f) * scale, Rand(-0.6f, 0.6f) * scale, vz + Rand(-0.5f, 0.5f), VGold, 14 + random.Next(14), 0.3f);
        for (var i = 0; i < 5 * scale; i++)
            AddP(PKind.Debris, x, y, z, Rand(-0.4f, 0.4f), Rand(0, 0.5f), vz + Rand(-0.2f, 0.2f), new Vector3(0.2f, 0.16f, 0.17f), 50, 0.4f);
        for (var i = 0; i < 4 * scale; i++)
            AddP(PKind.Smoke, x + Rand(-1, 1), y + Rand(-1, 1), z, Rand(-0.05f, 0.05f), 0.03f, vz * 0.9f, new Vector3(0.33f, 0.24f, 0.27f), 55, 1f * scale);
        Light(x, y, z, Fire, 5 * scale, 22 * scale, 26);
    }

    private void Fireworks(Flight f)
    {
        if (f.StageTick % 18 != 0 || f.StageTick > Flight.FinaleTicks - 60) return;
        var z = f.T + Rand(110, 170);
        AddP(PKind.Shell, f.X + Rand(-40, 40), f.Alt - 12, z, Rand(-0.1f, 0.1f), Rand(0.7f, 0.9f), f.Speed * 0.97f, new Vector3(2, 1.6f, 1), 40 + random.Next(15), 0.4f);
    }

    private bool BurstShell(P p)
    {
        Vector3[] colours = { new(2.6f, 0.6f, 0.4f), new(0.5f, 2.2f, 2.6f), new(2.6f, 2.2f, 0.6f), new(1.8f, 0.6f, 2.6f), new(0.7f, 2.6f, 0.9f) };
        var c = colours[random.Next(colours.Length)];
        for (var i = 0; i < 40; i++)
        {
            float a = Rand(0, MathF.PI * 2), e = Rand(-1.2f, 1.2f), sp = Rand(0.7f, 1.1f);
            AddP(PKind.Star, p.X, p.Y, p.Z, MathF.Cos(a) * MathF.Cos(e) * sp, MathF.Sin(e) * sp, p.Vz + MathF.Sin(a) * MathF.Cos(e) * sp, c, 40 + random.Next(25), 0.3f);
        }
        Light(p.X, p.Y, p.Z, c * 0.4f, 2.5f, 28, 24);
        return true;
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

    /// <summary>The lit scene for this tick, into <see cref="Frame"/> (no HUD).</summary>
    public void Render(Flight f)
    {
        var look = Looks(f);
        var lights = scene.Lights;
        lights.Clear();
        foreach (var fl in flashes)
        {
            var k = fl.Life / (float)fl.Max;
            lights.Add(new Light(fl.X, fl.Y, fl.Z, fl.C, fl.I * k * MathF.Sqrt(k), fl.Rad));
        }
        foreach (var m in f.PlayerMissiles) lights.Add(new Light(m.X, m.Y, m.Z, MissileGlow, 1.1f, 12));
        foreach (var s in f.EnemyShots.Where(s => s.Missile)) lights.Add(new Light(s.X, s.Y, s.Z, new Vector3(1, 0.35f, 0.25f), 0.8f, 9));
        foreach (var p in parts.Where(p => p.Kind == PKind.Flare)) lights.Add(new Light(p.X, p.Y, p.Z, new Vector3(1, 0.9f, 0.7f), 1.4f * p.Life / p.Max, 14));
        foreach (var t in f.Things.Where(t => t.Kind == Kind.Light)) lights.Add(new Light(t.X, 3, t.Z, new Vector3(0.8f, 0.85f, 1), 1.6f, 10));
        if (f.Stage != Stage.Lost && (f.Down == 0 || f.Down > Flight.DownTicks - 40))
            lights.Add(new Light(f.X, f.Alt - 2, f.T + 4, new Vector3(1, 0.55f, 0.25f), 0.9f, 9));
        if (muzzle > 0) lights.Add(new Light(f.X, f.Alt - 1.2f, f.T + 6, new Vector3(1, 0.85f, 0.5f), 0.8f, 10));
        if (lights.Count > 18) lights.RemoveRange(18, lights.Count - 18);

        scene.World(f, look, tick, lightning);
        DrawThings(f, look);
        DrawJet(f, look);
        if (look.Storm)
        {
            foreach (var (x, y, _) in rain)
                for (var k = 0; k < 3; k++) scene.Add(x + k * 0.35f, y - k, new Vector3(0.09f, 0.1f, 0.14f) + new Vector3(0.2f, 0.2f, 0.3f) * lightning);
            if (bolt != null && boltLife > 0)
            {
                var r = f.CameraRoll;
                float c = MathF.Cos(r), s = MathF.Sin(r), hy = f.HorizonY, k = boltLife / 10f;
                for (var i = 1; i < bolt.Length; i++)
                {
                    var (ax, ay) = bolt[i - 1];
                    var (bx, by) = bolt[i];
                    scene.Line(32 + ax * c + ay * s, hy - ax * s + ay * c, 32 + bx * c + by * s, hy - bx * s + by * c, new Vector3(2.2f, 2.3f, 3f) * k, 1);
                }
            }
        }
        foreach (var fl in flakes) scene.Add(fl.X, fl.Y, fl.C * (fl.Life / (float)fl.Max + 0.3f));
        var fb = scene.Fb;
        if (cloudWash > 0)
        {
            var a = cloudWash / 14f * 0.7f;
            var wash = scene.LightAt(f.X, f.Alt, f.T) * 0.9f + look.Key * 0.3f;
            for (var i = 0; i < 64 * 64; i++)
            {
                fb[i * 3] += (wash.X - fb[i * 3]) * a; fb[i * 3 + 1] += (wash.Y - fb[i * 3 + 1]) * a; fb[i * 3 + 2] += (wash.Z - fb[i * 3 + 2]) * a;
            }
        }
        if (flash > 0)
        {
            var a = flash / 8f * 0.6f;
            for (var i = 0; i < 64 * 64; i++) { fb[i * 3] += flashColor.X * a; fb[i * 3 + 1] += flashColor.Y * a; fb[i * 3 + 2] += flashColor.Z * a; }
        }
        scene.Post(Frame.Px, look.Exposure);
    }

    /// <summary>A whole frame: the lit scene, then the HUD, then shake, onto the display.</summary>
    public void Draw(IDisplay display, Flight f)
    {
        Render(f);
        DrawWords(f);
        DrawHud(Frame, f);
        Show(display);
    }

    /// <summary>Copies <see cref="Frame"/> to the panel, shaken.</summary>
    public void Show(IDisplay display)
    {
        var c = Frame;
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

    private void DrawThings(Flight f, Look look)
    {
        var items = new List<(float Dz, Action Draw)>();
        foreach (var t in f.Things)
        {
            var dz = t.Z - f.T;
            if (dz < 0.8f || dz > 420 || t.Kind == Kind.Arch) continue;
            items.Add((dz, () => DrawThing(f, look, t)));
        }
        foreach (var p in parts)
        {
            var dz = p.Z - f.T;
            if (dz < 0.8f) continue;
            items.Add((dz, () => DrawPart(f, look, p)));
        }
        foreach (var b in f.Bullets)
            items.Add((b.Z - f.T, () =>
            {
                if (!f.Project(b.X, b.Y, b.Z, out var x0, out var y0, out var bdz) || bdz < 4) return;
                if (f.Project(b.X, b.Y, b.Z - 3, out var x1, out var y1, out var tdz) && tdz > 3) scene.Line(x1, y1, x0, y0, new Vector3(1.6f, 1.25f, 0.55f));
                scene.Add(x0, y0, new Vector3(1.4f, 1.4f, 1.1f));
            }));
        foreach (var m in f.PlayerMissiles)
            items.Add((m.Z - f.T, () =>
            {
                if (!f.Project(m.X, m.Y, m.Z, out var x, out var y, out _)) return;
                scene.Glow(x, y, 2.2f, MissileGlow, 1.2f);
                scene.Add(x, y, new Vector3(2.5f, 2.3f, 1.8f));
            }));
        foreach (var s in f.EnemyShots)
            items.Add((s.Z - f.T, () =>
            {
                if (!f.Project(s.X, s.Y, s.Z, out var x, out var y, out var dz)) return;
                var rad = (s.Missile ? 0.7f : 0.5f) * Flight.F / dz;
                if (s.Missile)
                {
                    var blink = tick % 6 < 3;
                    scene.Glow(x, y, MathF.Min(4, MathF.Max(2, rad * 1.6f)), new Vector3(1.8f, 0.25f, 0.2f), 1);
                    scene.Add(x, y, blink ? new Vector3(2.6f, 2.4f, 2.2f) : new Vector3(2.4f, 0.4f, 0.3f));
                }
                else
                {
                    scene.Glow(x, y, MathF.Min(3, MathF.Max(1.2f, rad)), new Vector3(1.6f, 0.7f, 0.2f), 1);
                    scene.Add(x, y, new Vector3(1.8f, 1.6f, 1.0f));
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
                    var col = on ? new Vector3(0.8f, 2.4f, 1.1f) : new Vector3(0.15f, 0.45f, 0.25f);
                    scene.Glow(x, y, dz < 60 ? 2 : 1.2f, col, 1);
                }));
        }
        items.Sort((a, b) => b.Dz.CompareTo(a.Dz));
        foreach (var (_, draw) in items) draw();
    }

    private void DrawThing(Flight f, Look look, Thing t)
    {
        var roll = -f.CameraRoll;
        switch (t.Kind)
        {
            case Kind.Fighter:
            case Kind.Crosser:
                Place(f, look, Art.Fighter, t.X, t.Y, t.Z, t.Width, roll + t.Bank, EnemyDot, marker: true);
                break;
            case Kind.Drone:
                Place(f, look, Art.Drone, t.X, t.Y, t.Z, t.Width, roll + t.Bank, EnemyDot, marker: true);
                break;
            case Kind.Chaser:
                Place(f, look, Art.Chaser, t.X, t.Y, t.Z, t.Width, roll + t.Bank, EnemyDot, marker: true);
                break;
            case Kind.Boat:
                Place(f, look, Art.Boat, t.X, t.Y, t.Z, t.Width, roll, BoatDot, onSea: true, marker: true);
                break;
            case Kind.Sam:
                Place(f, look, Art.Sam, t.X, t.Y, t.Z, t.Width, roll, BoatDot, onSea: true, marker: true);
                break;
            case Kind.Light:
                DrawBeam(f, t);
                Place(f, look, Art.Searchlight, t.X, t.Y, t.Z, t.Width, roll, BoatDot, onSea: true, marker: true);
                break;
            case Kind.Bomber:
                var surface = t.Boss is BossType.Train or BossType.Battleship or BossType.Icebreaker;
                var hidden = t.Hidden && lightning < 0.3f;
                Place(f, look, Art.Boss(t.Boss), t.X, t.Y, t.Z, t.Width, roll + t.Bank * 0.3f + (t.Dying >= 0 ? (100 - t.Dying) * 0.004f : 0), EnemyDot,
                    onSea: surface, flash: t.Dying >= 0 && tick % 4 < 2, marker: !hidden, alpha: hidden ? 0.22f : 1);
                break;
            case Kind.Tanker:
                Place(f, look, Art.Tanker, t.X, t.Y, t.Z, t.Width, roll, Art.Rgb(176, 182, 196));
                break;
            case Kind.Rock:
                if (t.Variant >= 5) Mound(f, look, t, true);
                else Place(f, look, t.Variant == 9 ? Art.Island : Art.Rocks[t.Variant % Art.Rocks.Length], t.X, t.Y, t.Z, t.Width, roll, Art.Rgb(44, 28, 50), onSea: true);
                break;
            case Kind.Berg:
                Mound(f, look, t, true);
                break;
            case Kind.Cloud:
                DrawCloud(f, look, t);
                break;
        }
    }

    /// <summary>A searchlight's beam: a widening shaft of light swept from its foot, as the flight model has it.</summary>
    private void DrawBeam(Flight f, Thing t)
    {
        var (bx, by, bz) = Flight.Beam(t);
        var dz0 = t.Z - f.T;
        var len = 60f;
        if (dz0 + bz * len < 3) len = (dz0 - 3) / -bz;
        if (len < 2) return;
        var steps = 40;
        for (var k = 0; k <= steps; k++)
        {
            var s = len * k / steps;
            if (!f.Project(t.X + bx * s, t.Y + by * s, t.Z + bz * s, out var x, out var y, out var dz)) continue;
            if (dz > scene.Zb[Math.Clamp((int)y, 0, 63) * 64 + Math.Clamp((int)x, 0, 63)] + 4) continue;
            var w = (1.2f + s * 0.08f) * Flight.F / dz * 0.5f;
            var a = 0.16f * (1 - k / (float)steps) + 0.04f;
            scene.Glow(x, y, MathF.Min(6, MathF.Max(0.8f, w)), new Vector3(0.75f, 0.8f, 1f), a);
        }
    }

    /// <summary>An iceberg or a floe-bound mound: a lumpy dome, lit on the sun's side with a bright rim.</summary>
    private void Mound(Flight f, Look look, Thing t, bool ice)
    {
        if (!f.Project(t.X, 0, t.Z, out var sx, out var sy, out var dz)) return;
        var w = t.Width * Flight.F / dz;
        if (w < 1 || w > 100) return;
        var h = w * 0.55f;
        var li = scene.LightAt(t.X, 2, t.Z);
        var fog = scene.FogAt(dz) * 0.8f;
        var baseCol = ice ? new Vector3(0.62f, 0.7f, 0.85f) : new Vector3(0.16f, 0.08f, 0.15f);
        var cs = MathF.Cos(-f.CameraRoll);
        var sn = MathF.Sin(-f.CameraRoll);
        var half = MathF.Max(w, h) * 0.7f + 2;
        for (var y = (int)MathF.Floor(sy - half); y <= sy + half; y++)
        for (var x = (int)MathF.Floor(sx - half); x <= sx + half; x++)
        {
            float ox = x + 0.5f - sx, oy = y + 0.5f - sy;
            var u = (ox * cs + oy * sn) / (w / 2);
            var v = -(-ox * sn + oy * cs) / h;
            var top = (1 - u * u) * (0.75f + 0.25f * MathF.Sin(u * 5 + t.Variant * 2));
            if (v > top || v < 0) continue;
            var lit = u * look.KeyX < 0 ? 0.3f : 1;
            var rim = v > top - 0.12f ? 0.6f : 0;
            var col = baseCol * (li + look.Key * lit) + look.Key * (rim * 0.3f * lit);
            scene.Put(x, y, dz, Vector3.Lerp(col, look.Haze, fog));
        }
    }

    private void DrawCloud(Flight f, Look look, Thing t)
    {
        var w = t.Width;
        Span<(float X, float Y, float R)> puffs = stackalloc (float, float, float)[]
        {
            (-0.3f * w, 0, 0.26f * w), (0, 0.12f * w, 0.3f * w), (0.3f * w, 0.02f * w, 0.24f * w), (0.1f * w, -0.05f * w, 0.25f * w),
        };
        var li = scene.LightAt(t.X, t.Y, t.Z);
        foreach (var (ox, oy, rr) in puffs)
        {
            if (!f.Project(t.X + ox, t.Y + oy, t.Z, out var sx, out var sy, out var dz)) continue;
            var pr = rr * Flight.F / dz;
            if (pr < 0.6f) continue;
            var near = Math.Clamp((dz - 6) / 30, 0, 1) * MathF.Min(1, 1.2f - dz / 260);
            var ir = (int)MathF.Ceiling(pr);
            for (var j = -ir; j <= ir; j++)
            for (var i = -ir; i <= ir; i++)
            {
                var d2 = (i * i + j * j) / (pr * pr);
                if (d2 > 1) continue;
                var side = Math.Clamp(0.5f + (i / pr * look.KeyX - j / pr * look.KeyY) * 0.6f, 0, 1.2f);
                var col = (li * 1.6f + look.Key * (0.25f + side * 0.75f)) * 0.7f;
                if (look.Storm && lightning > 0.05f) col += new Vector3(0.8f, 0.85f, 1.2f) * (lightning * 1.6f);
                scene.Put((int)(sx + i), (int)(sy + j), dz, col, 0.3f * (1 - d2 * 0.5f) * near);
            }
        }
    }

    /// <summary>
    /// A sprite at a world position, sized by distance and turned by the camera's roll. Enemies
    /// (<paramref name="marker"/>) skip the haze, get a dark outline, and when too far off to make
    /// out they show as a bright cross instead of a speck, so they read against any sky.
    /// </summary>
    private void Place(Flight f, Look look, Sprite sprite, float x, float y, float z, float width, float angle, Color dot,
        bool onSea = false, bool flash = false, bool marker = false, float alpha = 1)
    {
        var height = width * sprite.H / sprite.W;
        if (!f.Project(x, onSea ? y + height / 2 : y, z, out var sx, out var sy, out var dz)) return;
        var px = width * Flight.F / dz;
        if (marker && px < 4.5f)
        {
            int ix = (int)sx, iy = (int)sy;
            var d = V(dot) * 1.3f;
            if (look.Night) d *= 0.6f + lightning;
            foreach (var (ox, oy) in new[] { (0, 0), (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1) })
                scene.Put(ix + ox, iy + oy, dz, new Vector3(0.01f, 0.01f, 0.02f));
            foreach (var (ox, oy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) scene.Put(ix + ox, iy + oy, dz, d);
            scene.Put(ix, iy, dz, Vector3.Lerp(d, VWhite * 1.4f, 0.6f));
            if (look.Night && sprite != Art.Boat) NavLights(sx, sy, MathF.Max(2, px), angle, dz);
            return;
        }
        if (px < 1.8f)
        {
            scene.Put((int)sx, (int)sy, dz, Vector3.Lerp(V(dot), look.Haze, MathF.Min(0.8f, dz / 400)));
            return;
        }
        var li = scene.LightAt(x, y, z);
        DrawSprite(sprite, sx, sy, px / sprite.W, angle, dz, marker ? 0 : MathF.Min(0.75f, MathF.Pow(dz / 360, 1.5f)) , flash, marker, li, look, alpha);
        if (look.Night && marker && sprite != Art.Boat && alpha >= 1) NavLights(sx, sy, px, angle, dz);
    }

    /// <summary>Wingtip lights for the night: red to port, green to starboard, blinking.</summary>
    private void NavLights(float sx, float sy, float px, float angle, float dz)
    {
        if (tick % 40 > 26) return;
        float c = MathF.Cos(angle), s = MathF.Sin(angle), h = px / 2;
        scene.Glow(sx - h * c, sy + h * s, 1.3f, new Vector3(2.4f, 0.2f, 0.15f), 1);
        scene.Glow(sx + h * c, sy - h * s, 1.3f, new Vector3(0.2f, 2.4f, 0.6f), 1);
    }

    private void DrawSprite(Sprite sp, float cx, float cy, float scale, float angle, float dz, float fog, bool flash, bool enemy, Vector3 li, Look look, float alpha = 1)
    {
        float cs = MathF.Cos(angle), sn = MathF.Sin(angle);
        var half = MathF.Sqrt(sp.W * sp.W + sp.H * sp.H) * scale / 2 + 2;
        int x0 = Math.Max(0, (int)MathF.Floor(cx - half)), x1 = Math.Min(63, (int)MathF.Ceiling(cx + half));
        int y0 = Math.Max(0, (int)MathF.Floor(cy - half)), y1 = Math.Min(63, (int)MathF.Ceiling(cy + half));
        if (x1 < x0 || y1 < y0) return;
        int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
        Span<int> cover = bw * bh <= 4096 ? stackalloc int[bw * bh] : new int[bw * bh];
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
        if (enemy && alpha >= 1)
            for (var by = 0; by < bh; by++)
            for (var bx = 0; bx < bw; bx++)
            {
                if (cover[by * bw + bx] != 0) continue;
                var edge = bx > 0 && cover[by * bw + bx - 1] != 0 || bx < bw - 1 && cover[by * bw + bx + 1] != 0 ||
                           by > 0 && cover[(by - 1) * bw + bx] != 0 || by < bh - 1 && cover[(by + 1) * bw + bx] != 0;
                if (edge) scene.Put(bx + x0, by + y0, dz, new Vector3(0.01f, 0.008f, 0.02f), 0.85f);
            }
        var night = look.Night && enemy ? 0.38f + lightning * 1.4f : 1;
        var warm = li - scene.Amb;
        for (var by = 0; by < bh; by++)
        for (var bx = 0; bx < bw; bx++)
        {
            var k = cover[by * bw + bx];
            if (k == 0) continue;
            var i = k - 1;
            var code = sp.Codes[i];
            var albedo = V(sp.Pixels[i]!.Value);
            Vector3 col;
            if (sp.Glow.Contains(code))
            {
                col = code switch
                {
                    'f' => tick % 4 < 2 ? new Vector3(2.6f, 1.3f, 0.3f) : new Vector3(2.4f, 0.9f, 0.25f),
                    'F' => tick % 4 < 2 ? new Vector3(2.8f, 2.4f, 1.2f) : new Vector3(2.6f, 1.6f, 0.5f),
                    'B' => tick % 30 < 15 ? albedo * 2.6f : albedo * 0.3f,
                    _ => albedo * 1.9f,
                };
            }
            else
            {
                // Lit from the key light's side, darker underneath.
                float u = (i % sp.W + 0.5f) / sp.W, v = (i / sp.W + 0.5f) / sp.H;
                var side = 0.5f + 0.5f * Math.Clamp(((u - 0.5f) * look.KeyX + (0.5f - v) * look.KeyY) * 2, -1, 1);
                if (enemy)
                {
                    // Enemies keep their livery (cyan: no stage's sky has it); light only shades it,
                    // plus a warm wash when something burns nearby.
                    col = albedo * ((0.55f + 0.75f * side) * 1.15f * night) + warm * 0.4f + VWhite * (lightning * 0.3f);
                }
                else col = albedo * (li * 1.25f + look.Key * (side * 0.85f));
            }
            if (flash) col = Vector3.Lerp(col, new Vector3(2, 1.6f, 1), 0.5f);
            if (fog > 0) col = Vector3.Lerp(col, look.Haze, fog);
            scene.Put(bx + x0, by + y0, dz, col, alpha);
        }
    }

    private void DrawPart(Flight f, Look look, P p)
    {
        if (!f.Project(p.X, p.Y, p.Z, out var x, out var y, out var dz)) return;
        var age = 1 - p.Life / (float)p.Max;
        switch (p.Kind)
        {
            case PKind.Spark:
                var sc = age < 0.3f ? Vector3.Lerp(VWhite * 2, p.C * 2, age / 0.3f) : Vector3.Lerp(p.C * 2, VHot, (age - 0.3f) / 0.7f);
                scene.Add(x, y, sc * (1 - age * 0.6f));
                break;
            case PKind.Star:
                scene.Add(x, y, p.C * (1 - age) * (age < 0.1f ? 1.6f : 1));
                if (age < 0.5f) scene.Add(x - p.Vx, y + p.Vy, p.C * (0.35f * (1 - age)));
                break;
            case PKind.Shell:
                scene.Glow(x, y, 1.2f, p.C, 1);
                break;
            case PKind.Flare:
                var fk = p.Life / (float)p.Max;
                scene.Glow(x, y, MathF.Max(1, 1.6f * Flight.F / dz * 0.3f), p.C * fk, 0.8f);
                scene.Add(x, y, p.C * fk);
                break;
            case PKind.Debris:
                scene.Put((int)x, (int)y, dz, p.C * (1 - age * 0.5f) + Fire * (1.5f * MathF.Max(0, 0.4f - age)));
                break;
            case PKind.Spray:
                scene.Put((int)x, (int)y, dz, p.C * (scene.Amb * 1.5f + look.Key * 0.6f) * 1.6f, 0.8f - age * 0.6f);
                break;
            case PKind.Glow:
                var gr = MathF.Max(0.8f, p.Size * Flight.F / dz * (1 - age));
                scene.Glow(x, y, gr + 0.5f, p.C, 1);
                break;
            case PKind.Smoke:
            {
                var sr = p.Size * Flight.F / dz;
                var li = scene.LightAt(p.X, p.Y, p.Z);
                var col = p.C * (li + look.Key * 0.35f);
                var a = 0.45f * (1 - age) * MathF.Min(1, dz / 12);
                if (sr < 0.7f) scene.Put((int)x, (int)y, dz, col, a);
                else Disc(x, y, MathF.Min(3, sr), dz, col, a * 0.7f);
                break;
            }
            case PKind.Blast:
            {
                var br = MathF.Min(10, MathF.Max(0.8f, p.Size * (0.35f + age * 0.85f) * Flight.F / dz));
                var bc = age < 0.12f ? new Vector3(3.2f, 3.1f, 2.7f) : age < 0.35f ? new Vector3(2.8f, 2.0f, 0.8f) : age < 0.6f ? new Vector3(2.2f, 0.9f, 0.25f) : new Vector3(0.7f, 0.18f, 0.12f);
                Disc(x, y, br, dz, bc, age < 0.6f ? 0.95f : MathF.Max(0, 1.4f - age * 1.3f));
                if (age < 0.5f) scene.Glow(x, y, br * 1.6f + 1, bc * 0.35f, 1 - age * 1.5f);
                break;
            }
        }
    }

    private void Disc(float cx, float cy, float r, float dz, Vector3 c, float a)
    {
        if (r < 1)
        {
            scene.Put((int)cx, (int)cy, dz, c, a);
            return;
        }
        var ir = (int)MathF.Ceiling(r);
        for (var j = -ir; j <= ir; j++)
        for (var i = -ir; i <= ir; i++)
            if (i * i + j * j <= r * r) scene.Put((int)(cx + i), (int)(cy + j), dz, c, a);
    }

    private void DrawJet(Flight f, Look look)
    {
        if (f.Stage == Stage.Lost) return;
        if (f.Invuln > 0 && tick % 8 < 3) return;
        var (x, y) = JetScreen(f);
        var angle = f.Bank * 0.6f + (f.Down > 0 ? (Flight.DownTicks - f.Down) * 0.12f : 0);
        // A shadow on the deck and the sea as it gets low.
        if (f.Alt < 9 && !f.CanyonAt(f.T))
        {
            var sy = (int)(y + 2 + f.Alt * 1.2f);
            for (var i = -6; i <= 6; i++)
            {
                var xx = (int)(x + i);
                if ((uint)xx < 64 && (uint)sy < 64)
                {
                    var j = (sy * 64 + xx) * 3;
                    scene.Fb[j] *= 0.45f; scene.Fb[j + 1] *= 0.45f; scene.Fb[j + 2] *= 0.45f;
                }
            }
        }
        var li = scene.LightAt(f.X, f.Alt - 2, f.T + 4);
        if (f.SpottedTicks > 0) li += new Vector3(0.6f, 0.65f, 0.8f);
        scene.Glow(x, y + 4, 4, new Vector3(1, 0.5f, 0.15f), 0.45f);
        DrawSprite(Art.Jet, x, y, 1, angle, 0.1f, 0, false, false, li, look);
        if (muzzle > 0)
        {
            scene.Add(x - 2, y - 4, new Vector3(2.6f, 2.3f, 1.4f));
            scene.Add(x + 2, y - 4, new Vector3(2.6f, 2.3f, 1.4f));
        }
        if (f.Down > 0 && tick % 2 == 0)
            flakes.Add(new Flake { X = x + Rand(-2, 2), Y = y, Vx = Rand(-0.3f, 0.3f), Vy = Rand(-0.8f, -0.2f), Life = 18, Max = 18, C = tick % 4 == 0 ? VGold * 2 : VHot * 2 });
    }

    // ---------- HUD, after the tone map ----------

    private static void Outlined(Canvas c, int x, int y, Color color, string text)
    {
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) TinyFont.Draw(c, x + dx, y + dy, Ink, text);
        TinyFont.Draw(c, x, y, color, text);
    }

    private static void OutlinedCentered(Canvas c, int y, Color color, string text) => Outlined(c, 32 - TinyFont.Width(text) / 2, y, color, text);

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

    private void DrawWords(Flight f)
    {
        foreach (var w in words)
        {
            if (!f.Project(w.X, w.Y, w.Z, out var x, out var y, out _)) continue;
            var col = w.Life < 8 && w.Life % 2 == 0 ? Mix(w.Color, Ink, 0.5f) : w.Color;
            Outlined(Frame, (int)x - TinyFont.Width(w.Text) / 2, (int)y - 6, col, w.Text);
        }
    }

    public void DrawHud(Canvas c, Flight f)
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
                var half = (int)Math.Clamp(t.Width * Flight.F / dz / 2 + 2, 3, 14);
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
        if (chainTicks > 0 && chainShow >= 2 && banner == 0)
        {
            var col = chainShow >= 6 ? Hot : chainShow >= 4 ? Gold : Cyan;
            Outlined(c, 1, 8, chainTicks < 12 && tick % 4 < 2 ? Mix(col, Ink, 0.5f) : col, $"X{chainShow}");
        }
        if (f.Stage is not (Stage.Deck or Stage.Done or Stage.Lost or Stage.Finale))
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
            var w = Math.Max(0, boss.Hp) * 30 / f.Def.BossHp;
            c.DrawRectangle(17, 8, 30, 2, Mix(Ink, Hot, 0.3f), Mix(Ink, Hot, 0.3f));
            if (w > 0) c.DrawRectangle(17, 8, w, 2, boss.Hidden ? Mix(Hot, Ink, 0.5f) : Hot, boss.Hidden ? Mix(Hot, Ink, 0.5f) : Hot);
        }

        // Incoming missile warning.
        if (f.Flying && f.EnemyShots.Any(s => s.Missile && s.Z - f.T < 90) && tick % 10 < 6 && banner == 0)
            OutlinedCentered(c, 11, LockRed, "MISSILE");

        // An arch ahead: how high you are against the gap.
        var arch = f.Things.FirstOrDefault(t => t.Kind == Kind.Arch && !t.Passed && t.Z - f.T < 160);
        if (arch != null && f.Flying && banner == 0)
        {
            var ok = f.Alt + 0.6f < Flight.ArchUnder(arch, f.X);
            if (!ok && blink) OutlinedCentered(c, 11, Hot, "PULL DOWN");
        }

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
            OutlinedCentered(c, 9, MathF.Abs(off) <= 1.2f ? Green : Gold, text);
        }

        // Banners and the stage tally.
        if (f.Stage is Stage.Deck && f.StageTick > 150 || f.Stage is Stage.Finale && f.StageTick > 200 || f.Stage == Stage.Done)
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
    /// and anything overtaking from behind shows below. Fighters cyan, ground targets orange, missiles red.
    /// </summary>
    private void DrawRadar(Canvas c, Flight f)
    {
        const int left = 49, top = 50, w = 14, h = 13, px = left + 7, py = top + 10;
        for (var y = top; y < top + h; y++)
        for (var x = left; x < left + w; x++)
            c.Blend(x, y, Ink, 0.7f);
        var rim = Mix(Ink, Green, 0.3f);
        for (var x = left; x < left + w; x++) c.SetPixel(x, top, rim);
        for (var y = top; y < top + h; y++) c.SetPixel(left, y, rim);
        (int X, int Y) Spot(float wx, float wz)
        {
            var rx = px + (int)MathF.Round(Math.Clamp((wx - f.X) / 7, -6, 6));
            var ry = py - (int)MathF.Round(Math.Clamp((wz - f.T) / 18, -2, 9));
            return (rx, ry);
        }
        foreach (var t in f.Things)
        {
            if (!t.Hostile || t.Dead || t.Escaping || t.Z - f.T > 170) continue;
            var (x, y) = Spot(t.X, t.Z);
            var ground = t.Kind is Kind.Boat or Kind.Sam or Kind.Light;
            var col = ground ? BoatDot : t.Locked && tick % 8 < 4 ? LockRed : EnemyDot;
            if (t.Hidden && tick % 4 < 2) continue;
            c.SetPixel(x, y, col);
            if (t.Kind == Kind.Bomber) { c.SetPixel(x - 1, y, col); c.SetPixel(x + 1, y, col); }
        }
        if (tick % 6 < 4)
            foreach (var s in f.EnemyShots.Where(s => s.Missile && s.Z - f.T < 170))
            {
                var (x, y) = Spot(s.X, s.Z);
                c.SetPixel(x, y, LockRed);
            }
        if (f.Stage is Stage.Approach && tick % 12 < 8)
        {
            var (x, y) = Spot(f.CarrierX, f.CarrierZ);
            c.SetPixel(x, y, Green);
        }
        c.SetPixel(px, py, White);
    }

    private void DrawTally(Canvas c, Flight f)
    {
        var since = f.Stage == Stage.Done ? 999 : f.Stage == Stage.Finale ? f.StageTick - 200 : f.StageTick - 150;
        for (var y = 6; y < 60; y++)
        for (var x = 0; x < 64; x++)
            c.Blend(x, y, Ink, 0.62f);
        TinyFont.DrawCentered(c, 32, 8, Gold, f.LastStage ? "SORTIE" : $"STAGE {f.StageIndex + 1}");
        TinyFont.DrawCentered(c, 32, 14, Gold, "COMPLETE");
        var lines = new List<(string Label, string Value)> { ("KILL", $"{f.KillRate}%"), ("BONUS", $"{f.KillBonus}") };
        if (!f.LastStage) lines.Add(("LAND", $"{f.LandingBonus}"));
        lines.Add(("JETS", $"{f.LivesBonus}"));
        for (var i = 0; i < lines.Count; i++)
        {
            if (since < 20 + i * 22) break;
            var y = 22 + i * 6;
            TinyFont.Draw(c, 4, y, Art.Rgb(190, 170, 200), lines[i].Label);
            TinyFont.Draw(c, 60 - TinyFont.Width(lines[i].Value), y, White, lines[i].Value);
        }
        // Medals, one by one, each a lit pip and its name.
        var medalsAt = 20 + lines.Count * 22;
        for (var i = 0; i < f.Medals.Count; i++)
        {
            if (since < medalsAt + i * 18) break;
            var y = 22 + lines.Count * 6 + 1;
            var x = 4 + i * 20;
            var col = i == 0 ? Gold : i == 1 ? Cyan : Green;
            if (f.Medals.Count > 3) x = 2 + i * 15;
            TinyFont.Draw(c, x, y, col, f.Medals[i].Length > 4 ? f.Medals[i][..4] : f.Medals[i]);
        }
        if (since >= medalsAt + f.Medals.Count * 18 + 10) TinyFont.DrawCentered(c, 32, 53, Gold, f.Score.ToString());
    }

    // ---------- Screens around play ----------

    /// <summary>The stage picker, over a live view of the chosen stage's sky.</summary>
    public void DrawPicker(IDisplay display, Flight preview, int choice, int unlocked)
    {
        Render(preview);
        var c = Frame;
        for (var y = 14; y < 44; y++)
        for (var x = 0; x < 64; x++)
            c.Blend(x, y, Ink, 0.55f);
        var def = Stages.All[choice];
        TinyFont.DrawCentered(c, 32, 4, Gold, "SUNSTRIKE");
        TinyFont.DrawCentered(c, 32, 17, Art.Rgb(190, 170, 200), $"STAGE {choice + 1}");
        TinyFont.DrawCentered(c, 32, 25, White, def.Top);
        TinyFont.DrawCentered(c, 32, 32, White, def.Bottom);
        if (tick % 30 < 20)
        {
            if (choice > 0) TinyFont.DrawCentered(c, 32, 10, Gold, "^");
            if (choice < unlocked - 1) TinyFont.DrawCentered(c, 32, 39, Gold, "V");
        }
        TinyFont.DrawCentered(c, 32, 54, tick % 40 < 28 ? Green : Mix(Green, Ink, 0.5f), "GREEN GO");
        tick++;
        Show(display);
    }

    /// <summary>After the last jet: continue from the stage's start, counting down.</summary>
    public void DrawContinue(IDisplay display, Flight f, int secondsLeft)
    {
        Render(f);
        var c = Frame;
        for (var y = 16; y < 46; y++)
        for (var x = 0; x < 64; x++)
            c.Blend(x, y, Ink, 0.65f);
        TinyFont.DrawCentered(c, 32, 19, Gold, "CONTINUE?");
        TinyFont.DrawCentered(c, 32, 27, White, secondsLeft.ToString(), 2);
        TinyFont.DrawCentered(c, 32, 40, tick % 30 < 20 ? Green : Mix(Green, Ink, 0.5f), "GREEN");
        Outlined(c, 1, 1, White, f.Score.ToString());
        Show(display);
    }
}
