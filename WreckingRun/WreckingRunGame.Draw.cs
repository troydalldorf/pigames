using System.Drawing;
using Core.Display;
using Core.Fonts;
using Core.Sounds;
using WreckingRun.Bits;

namespace WreckingRun;

public sealed partial class WreckingRunGame
{
    private static readonly Color[] Team = { Color.FromArgb(255, 118, 20), Color.FromArgb(20, 170, 235) };
    private static readonly Color Gold = Color.FromArgb(255, 205, 90), Pale = Color.FromArgb(200, 190, 175), Green = Color.FromArgb(80, 230, 110);
    private static readonly Color Fire = Color.FromArgb(255, 130, 40), Smoke = Color.FromArgb(64, 58, 54), Dust = Color.FromArgb(104, 92, 78), Blood = Color.FromArgb(170, 50, 30);
    private static readonly Color StripeRed = Color.FromArgb(170, 44, 28), StripeWhite = Color.FromArgb(150, 136, 122), FoeRed = Color.FromArgb(112, 26, 40), Barrel = Color.FromArgb(235, 225, 205);

    private readonly Random fx;
    private readonly LitCanvas canvas = new() { BloomStrength = 0.6f };
    private readonly float[] grain = new float[Yard.N * Yard.N];
    private readonly List<Spark> sparks = new();
    private readonly List<Glow> glows = new();
    private readonly List<Word> words = new();
    private readonly Dictionary<Sound, int> lastPlayed = new();
    private float shake;
    private RotatedDisplay? far;
    private IDisplay? farOf;

    private sealed class Spark { public float X, Y, Vx, Vy; public int Life; public Color Color; }
    private sealed class Glow { public float X, Y, R, Power; public int Life, Max; public Color Color; }
    private sealed class Word { public string Text = ""; public float X, Y; public int Life, Seat; public Color Color; }

    /// <summary>The last drawn frame's mean level, 0..1.</summary>
    public double MeanLevel() => canvas.MeanLevel();

    // ---------- Effects and sound ----------

    private void ClearFx() { sparks.Clear(); glows.Clear(); words.Clear(); shake = 0; }

    private void Puff(float x, float y, int n, Color c, float speed)
    {
        for (var i = 0; i < n && sparks.Count < 260; i++)
        {
            var (a, v) = (fx.NextSingle() * MathF.Tau, fx.NextSingle() * speed);
            sparks.Add(new Spark { X = x, Y = y, Vx = MathF.Cos(a) * v, Vy = MathF.Sin(a) * v, Life = 14 + fx.Next(22), Color = c });
        }
    }

    private void Light(float x, float y, float r, Color c, float power, int life) => glows.Add(new Glow { X = x, Y = y, R = r, Color = c, Power = power, Life = life, Max = life });
    private void Shake(float by) => shake = MathF.Max(shake, by);

    /// <summary>A word over the spot, the right way up for the seat it's for (-1 for both, each on its own side).</summary>
    private void Say(string text, float x, float y, Color c, int seat)
    {
        if (seat < 0 && TwoSeats) { Say(text, x, y + 4, c, 0); Say(text, x, y - 4, c, 1); return; }
        words.Add(new Word { Text = text, X = x, Y = y, Color = c, Seat = TwoSeats ? Math.Max(0, seat) : 0, Life = 55 });
    }

    /// <summary>Plays a sound, but not twice within a few ticks: one blast breaks a lot of wall.</summary>
    private void Play(Sound s, float gain, float pitch = 1, int gap = 4)
    {
        if (lastPlayed.TryGetValue(s, out var at) && tick - at < gap) return;
        lastPlayed[s] = tick;
        Audio.Play(s, gain, pitch);
    }

    private void OnEvent(Fx e)
    {
        switch (e.Kind)
        {
            case FxKind.Shell: Light(e.X, e.Y, 5, Fire, 0.5f, 5); Play(Sfx.HeavyShot, 0.35f); break;
            case FxKind.Shot: Light(e.X, e.Y, 3, Gold, 0.25f, 3); Play(Sfx.Shoot, 0.12f, e.Owner == 1 ? 1.1f : 1); break;
            case FxKind.FoeShot: Play(Sfx.EnemyShot, 0.16f); break;
            case FxKind.FoeShell: Light(e.X, e.Y, 4, Fire, 0.4f, 5); Play(Sfx.HeavyShot, 0.25f, 0.8f); break;
            case FxKind.Spark: Puff(e.X, e.Y, 2, Gold, 0.3f); break;
            case FxKind.Boom:
            case FxKind.FuelBoom:
                Puff(e.X, e.Y, (int)(e.Value * 3), Fire, e.Value * 0.09f);
                Puff(e.X, e.Y, (int)(e.Value * 2), Smoke, e.Value * 0.06f);
                Light(e.X, e.Y, e.Value * 1.9f, Fire, 0.75f, 10 + (int)e.Value);
                Shake(e.Value);
                if (e.Kind == FxKind.FuelBoom) Play(Sfx.BigExplosion, 0.55f, 1, 8);
                else Play(e.Value > 4 ? Sfx.Explosion : Sfx.SmallExplosion, e.Value > 4 ? 0.5f : 0.35f);
                break;
            case FxKind.CellDown: Puff(e.X, e.Y, 1, Dust, 0.25f); Play(Sfx.Break, 0.2f, 1, 6); break;
            case FxKind.PostDown: Puff(e.X, e.Y, 8, StripeWhite, 0.5f); Play(Sfx.Clang, 0.4f); break;
            case FxKind.Wobble: Play(Sfx.Warning, 0.4f); Play(Sfx.Scrape, 0.5f, 0.6f); break;
            case FxKind.Landed:
                Shake(14);
                Light(e.X, e.Y, 13, Fire, 0.35f, 14);
                for (var i = 0; i < 46; i++) Puff(e.X + (fx.NextSingle() - 0.5f) * 16, e.Y + (fx.NextSingle() - 0.5f) * 12, 1, Dust, 0.5f);
                if (e.Owner >= 0) Say($"+{(int)e.Value}", e.X, e.Y, Gold, e.Owner);
                Play(Sfx.BigExplosion, 0.6f, 0.8f);
                Play(Sfx.Crash, 0.5f);
                break;
            case FxKind.FoeDown:
                var troop = (FoeKind)(int)e.Value == FoeKind.Troop;
                Puff(e.X, e.Y, troop ? 4 : 10, troop ? Blood : Fire, 0.4f);
                if (!troop) { Light(e.X, e.Y, 8, Fire, 0.6f, 14); Shake(4); }
                Play(troop ? Sfx.Hit : Sfx.Explosion, troop ? 0.2f : 0.4f);
                break;
            case FxKind.Hurt: Play(Sfx.Hurt, 0.35f, e.Owner == 1 ? 1.1f : 1); break;
            case FxKind.BuggyLost:
                Puff(e.X, e.Y, 16, Team[e.Owner], 0.45f);
                Light(e.X, e.Y, 9, Fire, 0.7f, 16);
                Shake(6);
                Say("ON FOOT", e.X, e.Y - 5, Team[e.Owner], e.Owner);
                Play(Sfx.Explosion, 0.55f);
                break;
            case FxKind.RunnerDown:
            case FxKind.Out:
                Puff(e.X, e.Y, 8, Team[e.Owner], 0.3f);
                Play(Sfx.Die, e.Kind == FxKind.Out ? 0.6f : 0.4f);
                break;
            case FxKind.BuggyLanding: Play(Sfx.Alarm, 0.25f); break;
            case FxKind.BuggyLanded: Puff(e.X, e.Y, 10, Dust, 0.5f); Shake(3); Play(Sfx.Thud, 0.45f); break;
            case FxKind.Boarded: Play(Sfx.Rev, 0.5f); break;
            case FxKind.ChargeSet: Play(Sfx.Click, 0.4f); break;
            case FxKind.ChargeTick: Play(Sfx.TickTock, 0.35f, e.Value < 40 ? 1.3f : 1); break;
            case FxKind.Swapped:
                foreach (var d in Yard.Drivers)
                    if (d.Standing && (TwoSeats || d.Id == 0)) Say(d.FastGun ? "GUN" : "CANNON", d.X, d.Y - 5, Team[d.Id], d.Id);
                Play(Sfx.Teleport, 0.4f);
                break;
            case FxKind.PrisonOpen: Say("PICK UP", e.X, e.Y, Green, -1); Play(Sfx.PowerUp, 0.4f); break;
            case FxKind.PrisonerOut: Light(e.X, e.Y, 6, Green, 0.5f, 12); Say("+500", e.X, e.Y - 5, Green, e.Owner); Play(Sfx.Coin, 0.4f, 1 + e.Value * 0.06f, 1); break;
            case FxKind.PrisonerLost: Say("LOST", e.X, e.Y, Blood, -1); Play(Sfx.Miss, 0.4f); break;
            case FxKind.CrateOut: Play(Sfx.Spawn, 0.35f); break;
            case FxKind.Repaired: Light(e.X, e.Y, 6, Gold, 0.5f, 12); Say("REPAIRED", e.X, e.Y - 5, Gold, e.Owner); Play(Sfx.PowerUp, 0.5f); break;
            case FxKind.Reinforcements: Say("HURRY", 32, 30, Fire, -1); Play(Sfx.Alarm, 0.45f); break;
        }
    }

    private void StepFx()
    {
        foreach (var s in sparks) { s.X += s.Vx; s.Y += s.Vy; s.Vx *= 0.94f; s.Vy *= 0.94f; s.Life--; }
        foreach (var g in glows) g.Life--;
        foreach (var w in words) { w.Life--; w.Y += w.Seat == 1 ? 0.08f : -0.08f; }
        sparks.RemoveAll(s => s.Life <= 0);
        glows.RemoveAll(g => g.Life <= 0);
        words.RemoveAll(w => w.Life <= 0);
        shake *= 0.86f;
    }

    // ---------- Drawing ----------

    private int ox, oy;
    private static int R(float v) => (int)MathF.Round(v);
    private void Put(float x, float y, Color c, float k = 1) => canvas.Set(R(x) + ox, R(y) + oy, c.R / 255f * k, c.G / 255f * k, c.B / 255f * k);
    private void Add(float x, float y, Color c, float k) => canvas.Add(R(x) + ox, R(y) + oy, c.R / 255f * k, c.G / 255f * k, c.B / 255f * k);

    public void Draw(IDisplay display)
    {
        (ox, oy) = (R(MathF.Cos(tick * 2.4f) * shake / 9), R(MathF.Sin(tick * 3.1f) * shake / 9));
        canvas.Clear();
        DrawGround();
        DrawGuide();
        DrawFalls();
        DrawThings();
        foreach (var f in Yard.Foes) DrawFoe(f);
        foreach (var d in Yard.Drivers) DrawDriver(d);
        foreach (var b in Yard.Rounds)
        {
            var c = !b.Friendly ? Color.FromArgb(255, 40, 70) : b.Shell ? Color.FromArgb(255, 200, 110) : Color.FromArgb(255, 220, 90);
            Put(b.X, b.Y, c);
            Add(b.X - b.Vx, b.Y - b.Vy, c, 0.4f);
            if (b.Shell) Add(b.X - b.Vx * 2, b.Y - b.Vy * 2, c, 0.25f);
        }
        foreach (var s in sparks) Put(s.X, s.Y, s.Color, Math.Min(1, s.Life / 16f));
        foreach (var g in glows)
        {
            var k = g.Power * g.Life / g.Max;
            canvas.Glow(g.X + ox, g.Y + oy, g.R, g.Color.R / 255f * k, g.Color.G / 255f * k, g.Color.B / 255f * k);
        }
        DrawGauges();
        // A fuel chain can light half the panel: hold the whole frame down to what the supply can feed.
        var mean = 0f;
        foreach (var v in canvas.Buf) mean += Math.Min(1, v);
        mean /= canvas.Buf.Length;
        canvas.Exposure = mean > 0.16f ? 0.16f / mean : 1;
        canvas.Present(display);

        if (farOf != display) (far, farOf) = (new RotatedDisplay(display), display);
        foreach (var w in words)
        {
            var half = TinyFont.Width(w.Text) / 2 + 1;
            var (x, y) = w.Seat == 1 ? far!.ToScreen(R(w.X), R(w.Y)) : (R(w.X), R(w.Y));
            TinyFont.DrawCentered(w.Seat == 1 ? far! : display, Math.Clamp(x, half, 63 - half), Math.Clamp(y - 2, 2, 56), Dim(w.Color, Math.Min(1, w.Life / 20f)), w.Text);
        }
        DrawBanner(display, 0);
        if (TwoSeats) DrawBanner(far!, 1);
    }

    private static Color Dim(Color c, float k) => Color.FromArgb((int)(c.R * k), (int)(c.G * k), (int)(c.B * k));
    private static Color Rgb(float r, float g, float b, float k = 1) => Color.FromArgb((int)Math.Min(255, r * k), (int)Math.Min(255, g * k), (int)Math.Min(255, b * k));

    private static Color RoofOf(BuildingKind k) => k switch
    {
        BuildingKind.Barracks => Color.FromArgb(34, 46, 20),
        BuildingKind.Prison => Color.FromArgb(22, 44, 50),
        BuildingKind.Garage => Color.FromArgb(52, 38, 20),
        BuildingKind.Radar => Color.FromArgb(26, 32, 48),
        _ => Color.FromArgb(8, 6, 6),
    };

    private void DrawGround()
    {
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var i = y * 64 + x;
            var t = grain[i];
            var cell = Yard.Grid[i];
            var c = cell switch
            {
                Cell.Open => y is >= 30 and <= 33 && x < 36 ? Rgb(17, 13, 10, 0.82f + t * 0.3f) : Rgb(24, 14, 7, 0.82f + t * 0.3f),
                Cell.Rubble => Rgb(50, 42, 36, 0.5f + t * 0.8f),
                Cell.Fuel => (x + y) % 3 != 0 ? Rgb(150, 34, 16) : Rgb(200, 90, 20),
                Cell.Fence => Rgb(58, 56, 58),
                Cell.Gate => y / 2 % 2 == 1 ? Rgb(110, 78, 12) : Rgb(30, 24, 18),
                Cell.Rock => Rgb(44, 36, 30),
                _ => BuildingPixel(Yard.At(x, y)!, cell, x, y),
            };
            // Standing things throw a shadow down and to the right.
            if (cell is Cell.Open or Cell.Rubble && ((x > 0 && Yard.Solid(Yard.Grid[i - 1])) || (y > 0 && Yard.Solid(Yard.Grid[i - 64])))) c = Dim(c, 0.5f);
            Put(x, y, c);
        }
    }

    private Color BuildingPixel(Building b, Cell cell, int x, int y)
    {
        int lx = x - b.X, ly = y - b.Y;
        if (cell == Cell.Post)
        {
            var h = b.Posts[(lx >= b.W / 2 ? 1 : 0) + (ly >= b.H / 2 ? 2 : 0)] / (float)b.PostMax;
            return h > 0.99f ? Rgb(148, 140, 128) : Rgb(170, 60 + 60 * h, 30 + 30 * h);
        }
        if (cell == Cell.Wall)
        {
            var c = b.Kind == BuildingKind.Chimney ? Rgb(150, 40, 26) : Rgb(82, 80, 82);
            return Dim(c, 0.45f + 0.55f * Math.Clamp(Yard.Hp[y * 64 + x] / 3, 0, 1));
        }
        switch (b.Kind)
        {
            case BuildingKind.Prison when lx % 2 == 0: return Rgb(10, 20, 24);
            case BuildingKind.Barracks when lx == 5: return Rgb(20, 28, 12);
            case BuildingKind.Garage when ly % 3 == 0: return Rgb(34, 24, 12);
            case BuildingKind.Radar:
                float dx = lx - 5.5f, dy = ly - 5.5f;
                if (dx * dx + dy * dy > 21) break;
                var sweep = MathF.Atan2(dy, dx) - tick * 0.045f;
                sweep -= MathF.Floor(sweep / MathF.Tau) * MathF.Tau;
                return sweep > 5.5f ? Rgb(40, 190, 120) : Rgb(20, 58, 44);
        }
        return RoofOf(b.Kind);
    }

    private void DrawFalls()
    {
        foreach (var f in Yard.Falls)
        {
            var b = f.Building;
            if (f.Wobbling)
            {
                if (f.T % 5 == 0) Puff(b.X + fx.NextSingle() * b.W, b.Y + fx.NextSingle() * b.H, 1, Dust, 0.3f);
                // Flash the ground it's about to land on.
                var (x0, y0, w, h) = f.Strip(b.Reach);
                if (tick % 16 >= 9) continue;
                for (var y = y0; y < y0 + h; y++)
                for (var x = x0; x < x0 + w; x++)
                    if (x == x0 || y == y0 || x == x0 + w - 1 || y == y0 + h - 1) Add(x, y, Color.FromArgb(120, 24, 10), 0.8f);
                continue;
            }
            var (sx, sy, sw, sh) = f.Strip(R(f.Length));
            for (var y = sy; y < sy + sh; y++)
            for (var x = sx; x < sx + sw; x++)
            {
                var along = f.Dx != 0 ? x - b.X + 64 : y - b.Y + 64;
                var edge = f.Dx != 0 ? Math.Min(y - sy, sy + sh - 1 - y) : Math.Min(x - sx, sx + sw - 1 - x);
                var shade = edge switch { 0 => 0.45f, 1 => 0.8f, _ => 1 };
                if (b.Kind == BuildingKind.Chimney) Put(x, y, along / 4 % 2 == 1 ? StripeRed : StripeWhite, shade);
                else Put(x, y, RoofOf(b.Kind), shade * 1.5f);
            }
        }
    }

    private void DrawThings()
    {
        foreach (var p in Yard.Pads)
        {
            if (p.T > 0)
            {
                var r = 2 + Math.Min(p.T, Yard.LandTicks) / 30f;
                for (var a = 0; a < 12; a++) Add(p.X + MathF.Cos(a * 0.524f) * r, p.Y + MathF.Sin(a * 0.524f) * r, Team[p.Id], 0.5f);
                continue;
            }
            for (var j = -2; j <= 2; j++)
            for (var i = -2; i <= 2; i++)
                Put(p.X + i, p.Y + j, Team[p.Id], Math.Abs(i) == 2 && Math.Abs(j) == 2 ? 0.2f : tick % 30 < 15 ? 0.8f : 0.5f);
        }
        foreach (var c in Yard.Crates)
            for (var j = -1; j <= 1; j++)
            for (var i = -1; i <= 1; i++)
                Put(c.X + i, c.Y + j, i == 0 || j == 0 ? Color.White : Color.FromArgb(150, 24, 20), tick % 40 < 20 ? 0.9f : 0.6f);
        foreach (var c in Yard.Charges)
        {
            for (var j = 0; j < 2; j++) for (var i = 0; i < 2; i++) Put(c.X + i, c.Y + j, Color.FromArgb(30, 60, 30));
            Put(c.X, c.Y, Green, tick % (c.T > 40 ? 16 : 6) < 5 ? 1 : 0.25f);
        }
        foreach (var p in Yard.Prisoners) if (!p.Gone && p.Wait <= 0) Put(p.X, p.Y, Green, 0.7f + 0.3f * MathF.Sin(tick * 0.2f));
    }

    private void DrawFoe(Foe f)
    {
        var k = f.Flash > 0 ? 2f : 1f;
        if (f.Kind == FoeKind.Troop)
        {
            Put(f.X, f.Y, Color.FromArgb(190, 40, 52), k);
            Put(f.X, f.Y + 1, Color.FromArgb(60, 14, 18), tick % 20 < 10 ? 1 : 0.4f);
            return;
        }
        var n = f.Kind == FoeKind.Tank ? 2 : 1;
        for (var j = -n; j <= n; j++)
        for (var i = -n; i <= n; i++)
            Put(f.X + i, f.Y + j, n == 2 && Math.Abs(j) == 2 ? Color.FromArgb(50, 12, 20) : FoeRed, k);
        for (var d = 0; d <= n + 1; d++) Put(f.X + MathF.Cos(f.Aim) * d, f.Y + MathF.Sin(f.Aim) * d, Color.FromArgb(220, 90, 90));
    }

    private void DrawDriver(Driver d)
    {
        if (!d.Standing || (d.Inv > 0 && tick % 8 < 3)) return;
        var body = d.Hurt > 4 ? Color.FromArgb(220, 200, 190) : Team[d.Id];
        float ca = MathF.Cos(d.Aim), sa = MathF.Sin(d.Aim);
        if (d.OnFoot)
        {
            Put(d.X, d.Y, body);
            Put(d.X + ca * 1.3f, d.Y + sa * 1.3f, Pale, 0.7f);
            return;
        }
        int X = R(d.X), Y = R(d.Y);
        for (var j = -2; j <= 2; j++)
        for (var i = -2; i <= 2; i++)
        {
            float u = i * ca + j * sa, v = -i * sa + j * ca;
            if (Math.Abs(u) > 2.5f || Math.Abs(v) > 2.3f) continue;
            if (Math.Abs(v) > 1.5f) Put(X + i, Y + j, Math.Abs(u) > 0.8f ? Color.FromArgb(16, 14, 14) : body);
            else Put(X + i, Y + j, body, u > 0.8f ? 0.95f : u < -1 ? 0.4f : 0.65f);
        }
        // The cannon is long and single; the fast gun is short and double.
        for (var n = 0; n <= (d.FastGun ? 2 : 3); n++) Put(X + ca * n, Y + sa * n, Barrel, n == 0 ? 0.7f : 1);
        if (d.FastGun) Put(X - sa, Y + ca, Barrel, 0.8f);
        for (var n = 4; n < 9; n++) Add(X + ca * n, Y + sa * n, Color.FromArgb(70, 56, 30), (9 - n) / 7f);
    }

    /// <summary>Each seat's edge row: armour, charges, then the spare buggies they share.</summary>
    private void DrawGauges()
    {
        for (var x = 0; x < 64; x++) { canvas.Set(x, 0, 0, 0, 0); canvas.Set(x, 63, 0, 0, 0); }
        for (var id = 0; id < 2; id++)
        {
            var d = Yard.Drivers[id];
            void Dot(int n, Color c, float k) => canvas.Set(id == 0 ? n : 63 - n, id == 0 ? 63 : 0, c.R / 255f * k, c.G / 255f * k, c.B / 255f * k);
            for (var n = 0; n < Yard.MaxArmour; n++) Dot(1 + n * 2, Team[id], !d.OnFoot && !d.Out && n < d.Armour ? 0.9f : 0.12f);
            for (var n = 0; n < Yard.MaxCharges; n++) Dot(20 + n * 2, Green, n < d.Charges ? 0.8f : 0.1f);
            if (TwoSeats || id == 0) for (var n = 0; n < Yard.Spares; n++) Dot(62 - n * 2, Pale, 0.6f);
        }
    }

    private void DrawBanner(IDisplay d, int seat)
    {
        void Line(int y, Color c, string text, float k)
        {
            if (k <= 0) return;
            // A dark plate, so words read over walls.
            var w = TinyFont.Width(text);
            d.DrawRectangle(31 - w / 2, y - 1, w + 2, 7, Color.Black, Color.Black);
            TinyFont.DrawCentered(d, 32, y, Dim(c, k), text);
        }
        if (phase == Phase.Play && banner > 0)
        {
            var k = Math.Min(1, banner / 20f);
            // The first time, knowing which gun you have matters more than the number.
            if (Yard.Raid == 0) Line(38, Team[seat], Yard.Drivers[seat].FastGun ? "YOU: FAST GUN" : "YOU: CANNON", k);
            else Line(38, Pale, $"RAID {Yard.Raid + 1}", k);
            Line(45, Gold, "DROP THE RADAR", k);
        }
        else if (phase == Phase.Play && HintFor(seat) is { } hint)
        {
            Line(49, Gold, hint.Top, 1);
            Line(56, Gold, hint.Bottom, 1);
        }
        if (phase == Phase.Clear)
        {
            var k = Math.Min(1, (phaseTicks - 40) / 20f);
            Line(34, Gold, "RADAR DOWN", k);
            Line(41, Pale, $"LEVELLED {Yard.Levelled}", k);
            Line(48, Green, $"SAVED {Yard.Saved}", k);
            Line(55, Gold, $"+{ClearBonus}", k);
        }
        if (phase == Phase.Ending)
        {
            var k = Math.Min(1, phaseTicks / 20f);
            Line(38, Fire, "OUT OF BUGGIES", k);
            Line(45, Pale, $"{Yard.Score}", k);
        }
    }
}
