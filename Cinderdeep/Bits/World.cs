using Core.Sounds;

namespace Cinderdeep.Bits;

/// <summary>One tick of a player's controls, held state only: the world works out presses itself.</summary>
public record struct TinkerInput(bool Left, bool Right, bool Up, bool Down, bool Jump, bool Spark, bool Flask);

/// <summary>The player: a 3×5 tinker with a pointed hat, a spark caster and a flask.</summary>
public sealed class Tinker
{
    public const int Width = 3, Height = 5;
    public const int FlaskSize = 90;
    /// <summary>Hover fuel used per tick of hovering: 80 ticks, about 2.7 seconds.</summary>
    public const float HoverCost = 1 / 80f;

    public float X, Y, VX, VY;
    public int Face = 1;
    public float Hp = 100;
    public float Fuel = 1;
    public int Burn, Invulnerable, Cooldown, Walk;
    public int SinceJump = 99;
    public Mat FlaskMat = Mat.Empty;
    public int FlaskCount;
    /// <summary>0 idle, 1 scooping, 2 pouring: decided when Red goes down.</summary>
    public int FlaskMode;
    public float AimX = 1, AimY;
    public bool Grounded, InLiquid;
    public bool Dead;
    public int DeadTicks;
    public string Cause = "";
    public float CenterX => X + 1.5f;
    public float CenterY => Y + 2.5f;
}

public sealed class Mite
{
    public float X, Y, VX, VY;
    public int Dir = 1;
    public bool Bumped, Dead;
}

public sealed class Bolt
{
    public float X, Y, VX, VY;
    public int Ticks = 30;
    public bool Dead;
}

/// <summary>
/// One player's run through the caves: the grid, the tinker, mites, sparks in flight and the portal.
/// Caves come from (seed, depth), so two worlds with one seed get the same caves. Knows nothing about
/// screens or controllers.
/// </summary>
public sealed class World
{
    public const int ClearTicks = 45;
    public const int RetryDelay = 15;

    public readonly Grid Grid;
    public readonly int Seed;
    public Tinker P { get; private set; } = new();
    public readonly List<Mite> Mites = new();
    public readonly List<Bolt> Bolts = new();
    public int PortalX, PortalY;
    public int Depth { get; private set; }
    public int Gold { get; private set; }
    public int GoldAtStart { get; private set; }
    public int CavesCleared { get; private set; }
    public int MitesKilled { get; private set; }
    /// <summary>Counts down while the tinker steps through the portal; the next cave opens at 0.</summary>
    public int Clearing { get; private set; }
    public float Shake;
    /// <summary>Banner text and how long it stays.</summary>
    public string Message = "";
    public int MessageTicks;
    public int Ticks { get; private set; }
    /// <summary>Goes up each time a cave is built or rebuilt, so the view can snap its camera.</summary>
    public int Builds { get; private set; }
    /// <summary>Jump was pressed while dead, after the pause: the game decides whether to restart.</summary>
    public bool RetryRequested { get; private set; }

    private bool jumpWas, flaskWas;
    private int hoverSoundAt = -99, flaskSoundAt = -99, goldSoundAt = -99, blastSoundAt = -99;
    private readonly Rng fx;

    public World(int seed, int depth = 1)
    {
        Seed = seed;
        Grid = new Grid(seed);
        fx = new Rng(seed * 31 + 7);
        Depth = depth;
        Build();
    }

    public static int CaveSeed(int seed, int depth) => unchecked(seed * 7919 + depth * 131);

    private void Build()
    {
        Builds++;
        var layout = Cave.Generate(Grid, CaveSeed(Seed, Depth), Depth);
        PortalX = layout.PortalX;
        PortalY = layout.PortalY;
        Mites.Clear();
        foreach (var (x, y) in layout.Mites) Mites.Add(new Mite { X = x, Y = y, Dir = Grid.Rng.Sign() });
        Bolts.Clear();
        GoldAtStart = Gold;
        P = new Tinker { X = layout.SpawnX, Y = layout.SpawnY };
        Clearing = 0;
        RetryRequested = false;
        Message = "DEPTH " + Depth;
        MessageTicks = 60;
    }

    /// <summary>Back to the start of this cave, with the gold it was entered with.</summary>
    public void Restart()
    {
        Gold = GoldAtStart;
        Build();
    }

    public void Tick(TinkerInput input)
    {
        Ticks++;
        var jumpPressed = input.Jump && !jumpWas;
        var flaskPressed = input.Flask && !flaskWas;
        jumpWas = input.Jump;
        flaskWas = input.Flask;

        Grid.Step();
        Grid.UpdateParticles(P.CenterX, P.CenterY);
        UpdateBolts();
        HandleBlasts();
        UpdateMites();
        UpdateTinker(input, jumpPressed, flaskPressed);
        HandleBlasts();
        if (Shake > 0) Shake = MathF.Max(0, Shake - .5f);
        if (MessageTicks > 0 && !P.Dead) MessageTicks--;
        if (Clearing > 0 && --Clearing == 0)
        {
            Depth++;
            CavesCleared++;
            Build();
        }
    }

    private float R() => fx.F();

    private void CoinSound()
    {
        if (Ticks - goldSoundAt < 4) return;
        goldSoundAt = Ticks;
        Sfx.PlayVaried(Sfx.Coin, 0.7f);
    }

    private void FlaskSound(float pitch)
    {
        if (Ticks - flaskSoundAt < 5) return;
        flaskSoundAt = Ticks;
        Sfx.Play(CinderdeepSounds.Flask, 0.7f, pitch);
    }

    // ---------- Bodies ----------

    private bool Free(float x, float y, int w, int h) => Cave.Free(Grid, x, y, w, h);

    private bool OnGround(float x, float y, int w, int h)
    {
        var x0 = (int)MathF.Floor(x);
        var yy = (int)MathF.Floor(y) + h;
        for (var xx = x0; xx < x0 + w; xx++)
            if (Grid.BlocksAt(xx, yy)) return true;
        return false;
    }

    /// <summary>Moves a body by its velocity, stepping up small ledges when on the ground. Returns true if a wall stopped it.</summary>
    private bool Move(ref float x, ref float y, ref float vx, ref float vy, int w, int h, bool grounded)
    {
        var bumped = false;
        var nx = x + vx;
        if (Free(nx, y, w, h)) x = nx;
        else if (grounded && Free(nx, y - 1, w, h)) { x = nx; y -= 1; }
        else if (grounded && w > 2 && Free(nx, y - 2, w, h)) { x = nx; y -= 2; }
        else { vx = 0; bumped = true; }
        var rem = vy;
        while (rem != 0)
        {
            var s = Math.Clamp(rem, -1, 1);
            if (Free(x, y + s, w, h)) { y += s; rem -= s; }
            else { y = MathF.Floor(y); vy = 0; break; }
        }
        return bumped;
    }

    // ---------- The tinker ----------

    private void Hurt(float amount, string cause)
    {
        if (P.Dead) return;
        P.Hp -= amount;
        if (amount >= 5 && P.Hp > 0) Sfx.Play(Sfx.Hurt);
        P.Cause = cause;
        if (P.Hp <= 0) Die();
    }

    private void Die()
    {
        P.Dead = true;
        Sfx.Play(Sfx.Die);
        P.DeadTicks = 0;
        P.Hp = 0;
        Message = P.Cause;
        MessageTicks = int.MaxValue;
        Shake = 6;
        for (var k = 0; k < 24; k++)
            Grid.Add(P.CenterX, P.CenterY, (R() - .5f) * 2.2f, -R() * 2.2f, k % 3 == 0 ? Mat.Fire : Mat.Ice, ParticleMode.Spark, 20 + (int)(R() * 20));
    }

    private void UpdateTinker(TinkerInput input, bool jumpPressed, bool flaskPressed)
    {
        var p = P;
        if (p.Dead)
        {
            p.DeadTicks++;
            if (jumpPressed && p.DeadTicks > RetryDelay) RetryRequested = true;
            return;
        }
        if (Clearing > 0) return;

        // Buried by falling sand: climb out, or shrug the powder off.
        if (!Free(p.X, p.Y, 3, 5))
        {
            if (Free(p.X, p.Y - 1, 3, 5)) p.Y -= 1;
            else if (Free(p.X, p.Y - 2, 3, 5)) p.Y -= 2;
            else
            {
                int bx = (int)MathF.Floor(p.X), by = (int)MathF.Floor(p.Y);
                for (var y = by; y < by + 5; y++)
                for (var x = bx; x < bx + 3; x++)
                {
                    if (!Grid.InBounds(x, y)) continue;
                    var j = Grid.Idx(x, y);
                    if (Materials.KindOf[(int)Grid.M[j]] != Kind.Powder) continue;
                    Grid.Add(x, y, (R() - .5f) * .8f, -1 - R(), Grid.M[j], ParticleMode.Debris);
                    Grid.M[j] = Mat.Empty;
                }
            }
        }

        var g = OnGround(p.X, p.Y, 3, 5);
        p.Grounded = g;
        int liquid = 0, water = 0, lava = 0, acid = 0, fire = 0;
        int x0 = (int)MathF.Floor(p.X), y0 = (int)MathF.Floor(p.Y);
        for (var y = y0 - 1; y < y0 + 6; y++)
        for (var x = x0 - 1; x < x0 + 4; x++)
        {
            if (!Grid.InBounds(x, y)) continue;
            var j = Grid.Idx(x, y);
            var t = Grid.M[j];
            if (t == Mat.Gold)
            {
                Grid.M[j] = Mat.Empty;
                Gold++;
                CoinSound();
                Grid.Add(x, y, 0, -.6f, Mat.Gold, ParticleMode.Spark, 10);
                continue;
            }
            if (x < x0 || x > x0 + 2 || y < y0 || y > y0 + 4) continue;
            if (Materials.KindOf[(int)t] == Kind.Liquid) liquid++;
            if (t == Mat.Water) water++;
            else if (t == Mat.Lava) lava++;
            else if (t == Mat.Acid) acid++;
            else if (t == Mat.Fire && Grid.Life[j] > Grid.FlashLife) fire++;
        }
        var inLiquid = liquid >= 3;
        p.InLiquid = inLiquid;

        var want = ((input.Right ? 1 : 0) - (input.Left ? 1 : 0)) * (inLiquid ? .45f : .7f);
        p.VX += (want - p.VX) * (g ? .45f : .2f);
        if (input.Left && !input.Right) p.Face = -1;
        if (input.Right && !input.Left) p.Face = 1;
        if (want != 0 && g) p.Walk++;

        p.VY += inLiquid ? .04f : .13f;
        if (jumpPressed && g)
        {
            p.VY = -1.55f;
            p.SinceJump = 0;
            Sfx.Play(Sfx.Jump, 0.8f);
        }
        if (inLiquid && input.Jump) p.VY = MathF.Max(p.VY - .12f, -.75f);
        else if (input.Jump && !g && p.SinceJump > 6 && p.Fuel > 0)
        {
            if (p.VY > -.9f) p.VY = MathF.Max(p.VY - .26f, -.9f);
            p.Fuel -= Tinker.HoverCost;
            if (Ticks - hoverSoundAt >= 4) { hoverSoundAt = Ticks; Sfx.Play(CinderdeepSounds.Hover, 0.6f); }
            if (R() < .7f) Grid.Add(p.X + .5f + R() * 2, p.Y + 5, (R() - .5f) * .3f, .4f + R() * .3f, Mat.Lava, ParticleMode.Spark, 5);
        }
        p.SinceJump++;
        if (g) p.Fuel = MathF.Min(1, p.Fuel + 1 / 35f);
        p.VY = MathF.Min(p.VY, inLiquid ? .6f : 2.4f);
        Move(ref p.X, ref p.Y, ref p.VX, ref p.VY, 3, 5, g);

        if (lava > 0)
        {
            p.Burn = 90;
            Hurt(1.1f, "MELTED");
        }
        if (acid > 0) Hurt(.5f + .12f * acid, "DISSOLVED");
        if (fire > 0) p.Burn = Math.Max(p.Burn, 45);
        if (water > 0 && p.Burn > 0)
        {
            p.Burn = 0;
            Grid.Add(p.CenterX, p.Y, 0, -.5f, Mat.Steam, ParticleMode.Spark, 12);
        }
        if (p.Burn > 0)
        {
            p.Burn--;
            Hurt(.22f, "BURNED");
            if (R() < .5f) Grid.Add(p.X + R() * 3, p.Y + R() * 4, (R() - .5f) * .3f, -.4f - R() * .4f, Mat.Fire, ParticleMode.Spark, 8);
            if (R() < .08f)
            {
                var fx2 = x0 + (int)(R() * 3);
                var fy = y0 + 5;
                if (Grid.InBounds(fx2, fy) && Materials.Flammability[(int)Grid.At(fx2, fy)] > 0) Grid.Ignite(Grid.Idx(fx2, fy));
            }
        }
        if (p.Invulnerable > 0) p.Invulnerable--;
        if (p.Dead) return;

        // Aim: the facing way, or up and down with the stick (diagonal while also walking).
        float ax = p.Face, ay = 0;
        if (input.Up)
        {
            ay = -1;
            if (!input.Left && !input.Right) ax = 0;
        }
        else if (input.Down)
        {
            ay = 1;
            if (!input.Left && !input.Right) ax = 0;
        }
        var len = MathF.Sqrt(ax * ax + ay * ay);
        p.AimX = ax / len;
        p.AimY = ay / len;

        if (p.Cooldown > 0) p.Cooldown--;
        if (input.Spark && p.Cooldown == 0)
        {
            p.Cooldown = 8;
            Sfx.PlayVaried(CinderdeepSounds.Spark);
            Bolts.Add(new Bolt { X = p.CenterX + p.AimX * 2, Y = p.Y + 2 + p.AimY * 2.6f, VX = p.AimX * 2.8f, VY = p.AimY * 2.8f });
        }

        UpdateFlask(input, flaskPressed);

        foreach (var m in Mites)
        {
            if (m.Dead || p.Invulnerable > 0) continue;
            if (m.X < p.X + 3 && m.X + 3 > p.X && m.Y < p.Y + 5 && m.Y + 2 > p.Y)
            {
                Hurt(12, "EATEN");
                p.Invulnerable = 30;
                p.VX = p.X >= m.X ? 1.2f : -1.2f;
                p.VY = -1;
            }
        }

        if (!p.Dead && p.X + 3 > PortalX && p.X < PortalX + 5 && p.Y + 5 > PortalY && p.Y < PortalY + 7)
        {
            Clearing = ClearTicks;
            Sfx.Play(CinderdeepSounds.Portal);
            Message = "DEPTH CLEAR";
            MessageTicks = ClearTicks;
            for (var k = 0; k < 30; k++)
            {
                var a = R() * 6.283f;
                Grid.Add(PortalX + 2.5f, PortalY + 3.5f, MathF.Cos(a) * 1.5f, MathF.Sin(a) * 1.5f, k % 2 == 0 ? Mat.Ice : Mat.Gold, ParticleMode.Spark, 20);
            }
        }
    }

    /// <summary>
    /// Red held with an empty flask scoops liquid or powder from just ahead (gold goes straight into the
    /// purse). Red held with something in it pours a stream the way you aim. The choice is made when Red
    /// goes down, so one hold either fills or empties.
    /// </summary>
    private void UpdateFlask(TinkerInput input, bool pressed)
    {
        var p = P;
        if (pressed) p.FlaskMode = p.FlaskCount > 0 ? 2 : 1;
        if (!input.Flask) p.FlaskMode = 0;
        if (p.FlaskMode == 1 && p.FlaskCount < Tinker.FlaskSize)
        {
            var cx = p.CenterX + p.AimX * 5;
            var cy = p.CenterY + p.AimY * 5;
            var got = 0;
            for (var k = 0; k < 40 && got < 3; k++)
            {
                var x = (int)MathF.Round(cx + R() * 9 - 4.5f);
                var y = (int)MathF.Round(cy + R() * 9 - 4.5f);
                if (x < 1 || y < 1 || x > Grid.W - 2 || y > Grid.H - 2) continue;
                var j = Grid.Idx(x, y);
                var t = Grid.M[j];
                if (!Materials.Pourable(t)) continue;
                if (t == Mat.Gold)
                {
                    Grid.M[j] = Mat.Empty;
                    Gold++;
                    CoinSound();
                    Grid.Add(x, y, 0, 0, t, ParticleMode.Suck, 30);
                    got++;
                    continue;
                }
                if (p.FlaskCount != 0 && t != p.FlaskMat) continue;
                p.FlaskMat = t;
                p.FlaskCount++;
                FlaskSound(1.1f);
                Grid.M[j] = Mat.Empty;
                Grid.Add(x, y, 0, 0, t, ParticleMode.Suck, 30);
                got++;
                if (p.FlaskCount >= Tinker.FlaskSize) break;
            }
        }
        if (p.FlaskMode != 2 || p.FlaskCount <= 0) return;
        FlaskSound(0.8f);
        for (var k = 0; k < 2 && p.FlaskCount > 0; k++)
        {
            var sp = 1.5f + R() * .4f;
            Grid.Add(p.CenterX + p.AimX * 2.2f, p.Y + 2 + p.AimY * 2.6f,
                p.AimX * sp + (R() - .5f) * .3f + p.VX * .5f, p.AimY * sp + (R() - .5f) * .3f - (p.AimY == 0 ? .25f : 0),
                p.FlaskMat, ParticleMode.Debris);
            p.FlaskCount--;
        }
        if (p.FlaskCount == 0) p.FlaskMat = Mat.Empty;
    }

    // ---------- Mites, bolts and blasts ----------

    private void KillMite(Mite m)
    {
        if (m.Dead) return;
        m.Dead = true;
        MitesKilled++;
        Sfx.PlayVaried(Sfx.Pop);
        for (var k = 0; k < 3; k++) Grid.Add(m.X + 1, m.Y, (R() - .5f) * 1.4f, -1 - R(), Mat.Gold, ParticleMode.Debris);
        for (var k = 0; k < 8; k++)
        {
            var s = Grid.Add(m.X + 1, m.Y + 1, (R() - .5f) * 1.6f, -R() * 1.6f, Mat.Empty, ParticleMode.Spark, 10);
            if (s != null) s.Tint = (255, 79, 160);
        }
    }

    private void UpdateMites()
    {
        foreach (var m in Mites)
        {
            if (m.Dead) continue;
            var g = OnGround(m.X, m.Y, 3, 2);
            var dx = P.X - m.X;
            var near = !P.Dead && Math.Abs(dx) < 36 && Math.Abs(P.Y + 3 - m.Y) < 18;
            if (near) m.Dir = dx >= 0 ? 1 : -1;
            else if (g && !Grid.BlocksAt((int)MathF.Floor(m.X) + (m.Dir > 0 ? 3 : -1), (int)MathF.Floor(m.Y) + 2)) m.Dir = -m.Dir;
            m.VY = MathF.Min(m.VY + .13f, 2);
            if (g && near && Math.Abs(dx) < 14 && R() < .04f) m.VY = -1.3f;
            m.VX = (near ? .36f : .22f) * m.Dir;
            var bumped = Move(ref m.X, ref m.Y, ref m.VX, ref m.VY, 3, 2, g);
            if (bumped && !near) m.Dir = -m.Dir;
            int x0 = (int)MathF.Floor(m.X), y0 = (int)MathF.Floor(m.Y);
            for (var y = y0; y < y0 + 2 && !m.Dead; y++)
            for (var x = x0; x < x0 + 3; x++)
            {
                var t = Grid.At(x, y);
                if (t is Mat.Fire or Mat.Lava or Mat.Acid)
                {
                    KillMite(m);
                    break;
                }
            }
        }
        Mites.RemoveAll(m => m.Dead);
    }

    private void UpdateBolts()
    {
        foreach (var b in Bolts)
        {
            for (var s = 0; s < 3 && !b.Dead; s++)
            {
                b.X += b.VX / 3;
                b.Y += b.VY / 3;
                int x = (int)b.X, y = (int)b.Y;
                if (x < 1 || y < 1 || x > Grid.W - 2 || y > Grid.H - 2)
                {
                    b.Dead = true;
                    break;
                }
                var t = Grid.M[Grid.Idx(x, y)];
                if (t != Mat.Empty && Materials.KindOf[(int)t] != Kind.Gas)
                {
                    b.Dead = true;
                    Grid.Explode(x, y, 2.6f, 1);
                    break;
                }
                foreach (var m in Mites)
                {
                    if (m.Dead || x < m.X - .5f || x >= m.X + 3.5f || y < m.Y - .5f || y >= m.Y + 2.5f) continue;
                    KillMite(m);
                    Grid.Explode(x, y, 2, 1);
                    b.Dead = true;
                    break;
                }
            }
            if (!b.Dead && R() < .8f) Grid.Add(b.X, b.Y, (R() - .5f) * .2f, (R() - .5f) * .2f, Mat.Fire, ParticleMode.Spark, 4);
            if (--b.Ticks > 0 || b.Dead) continue;
            b.Dead = true;
            for (var k = 0; k < 4; k++) Grid.Add(b.X, b.Y, R() - .5f, R() - .5f, Mat.Fire, ParticleMode.Spark, 5);
        }
        Bolts.RemoveAll(b => b.Dead);
    }

    /// <summary>Explosions hurt: gunpowder blasts hurt the tinker (sparks don't), and any blast kills mites.</summary>
    private void HandleBlasts()
    {
        foreach (var b in Grid.Blasts)
        {
            Shake = MathF.Max(Shake, b.Power * 3);
            if (b.Power >= 2 && Ticks - blastSoundAt >= 3) { blastSoundAt = Ticks; Sfx.PlayVaried(CinderdeepSounds.Blast); }
            foreach (var m in Mites)
                if (!m.Dead && MathF.Sqrt(Sq(m.X + 1.5f - b.X) + Sq(m.Y + 1 - b.Y)) < b.Radius + 1.5f)
                    KillMite(m);
            if (P.Dead || b.Power < 2 || Clearing > 0) continue;
            var dx = P.CenterX - b.X;
            var dy = P.CenterY - b.Y;
            var d = MathF.Sqrt(dx * dx + dy * dy);
            if (d >= b.Radius + 3) continue;
            Hurt(38 * (1 - d / (b.Radius + 3)), "BLOWN UP");
            P.VX += (dx >= 0 ? 1 : -1) * 1.4f;
            P.VY -= 1.6f;
            P.Burn = Math.Max(P.Burn, 30);
        }
        Grid.Blasts.Clear();
        Mites.RemoveAll(m => m.Dead);
    }

    private static float Sq(float v) => v * v;
}
