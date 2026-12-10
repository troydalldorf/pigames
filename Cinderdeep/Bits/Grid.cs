namespace Cinderdeep.Bits;

/// <summary>A flying pixel: debris that lands as a grain, a glowing spark that fades, or a grain being sucked into the flask.</summary>
public sealed class Particle
{
    public float X, Y, VX, VY;
    public Mat Mat;
    public ParticleMode Mode;
    public int Life;
    /// <summary>Overrides the material's colour for sparks (mite goo, for example).</summary>
    public (byte R, byte G, byte B)? Tint;
    public bool Dead;
}

public enum ParticleMode : byte
{
    /// <summary>Falls under gravity and becomes a grain where it lands.</summary>
    Debris,
    /// <summary>A short-lived glow that drifts and fades.</summary>
    Spark,
    /// <summary>Flies to the tinker (being scooped into the flask).</summary>
    Suck,
}

/// <summary>An explosion that happened during a tick, for the world to hurt things with.</summary>
public readonly record struct Blast(int X, int Y, float Radius, int Power);

/// <summary>
/// The cave: every grain is a byte of material, a byte of life (fuel for fire, lifetime for gases) and
/// a byte of shade. Each tick every moving grain looks only at its neighbours: powders fall and slide,
/// liquids fall and spread, gases rise and fade, fire spreads and burns out, lava cools to stone on
/// water, acid eats what it touches, gunpowder goes off in chains. Solids never move, so a still cave
/// costs almost nothing.
/// </summary>
public sealed class Grid
{
    public const int W = 200, H = 100, N = W * H;
    public const int MaxParticles = 900;
    /// <summary>Fire this short-lived is a blast's flash: it lights things but doesn't set the tinker alight.</summary>
    public const int FlashLife = 4;

    public readonly Mat[] M = new Mat[N];
    public readonly byte[] Life = new byte[N];
    public readonly byte[] Shade = new byte[N];
    private readonly ushort[] stamp = new ushort[N];
    private readonly List<int> boom = new();
    private static readonly int[] Nb = { -W, 1, W, -1 };

    public readonly List<Particle> Particles = new();
    public readonly List<Blast> Blasts = new();
    public readonly Rng Rng;
    public ushort T { get; private set; } = 1;
    /// <summary>Grains that moved or burned in the last tick.</summary>
    public int Moving { get; private set; }

    public Grid(int seed) => Rng = new Rng(seed);

    public static int Idx(int x, int y) => y * W + x;
    public static bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < W && y < H;
    public static bool Edge(int i)
    {
        var x = i % W;
        var y = i / W;
        return x < 2 || y < 2 || x > W - 3 || y > H - 3;
    }

    public Mat At(int x, int y) => InBounds(x, y) ? M[y * W + x] : Mat.Rock;
    public bool BlocksAt(int x, int y) => !InBounds(x, y) || Materials.Blocks(M[y * W + x]);

    private static Kind K(Mat m) => Materials.KindOf[(int)m];

    public void Put(int i, Mat m, int life = 0)
    {
        M[i] = m;
        Life[i] = (byte)Math.Clamp(life > 0 ? life : K(m) == Kind.Gas ? 30 : 0, 0, 255);
        Shade[i] = (byte)Rng.Next();
        stamp[i] = T;
    }

    private void Swap(int i, int j)
    {
        (M[i], M[j]) = (M[j], M[i]);
        (Life[i], Life[j]) = (Life[j], Life[i]);
        (Shade[i], Shade[j]) = (Shade[j], Shade[i]);
        stamp[i] = T;
        stamp[j] = T;
    }

    /// <summary>Can material c move into cell j: empty, a gas, or a lighter liquid.</summary>
    private bool CanEnter(Mat c, int j)
    {
        var t = M[j];
        if (t == Mat.Empty) return true;
        var k = K(t);
        if (k == Kind.Gas) return true;
        return k == Kind.Liquid && Materials.Density[(int)c] > Materials.Density[(int)t];
    }

    public void Ignite(int j)
    {
        var t = M[j];
        if (t == Mat.Powder)
        {
            Put(j, Mat.Fire, 5);
            boom.Add(j);
            return;
        }
        var r = Rng.F();
        Put(j, Mat.Fire, t switch
        {
            Mat.Wood => 50 + (int)(r * 70),
            Mat.Moss => 14 + (int)(r * 14),
            Mat.Oil => 22 + (int)(r * 22),
            _ => 8,
        });
    }

    public void Step()
    {
        T = T == ushort.MaxValue ? (ushort)1 : (ushort)(T + 1);
        Moving = 0;
        var ltr = (T & 1) == 1;
        for (var y = H - 2; y > 0; y--)
        {
            var row = y * W;
            for (var k = 1; k < W - 1; k++)
            {
                var i = row + (ltr ? k : W - 1 - k);
                var c = M[i];
                if (c == Mat.Empty || stamp[i] == T) continue;
                switch (K(c))
                {
                    case Kind.Powder: Powder(i, c); break;
                    case Kind.Liquid: Liquid(i, c); break;
                    case Kind.Gas:
                        if (c == Mat.Fire) Fire(i);
                        else Gas(i, c);
                        break;
                }
            }
        }
        // Gunpowder lit this tick goes off now; each blast can light more of the vein.
        for (var n = 0; boom.Count > 0 && n < 80; n++)
        {
            var j = boom[^1];
            boom.RemoveAt(boom.Count - 1);
            Explode(j % W, j / W, 3.6f, 2);
        }
        boom.Clear();
    }

    private void Powder(int i, Mat c)
    {
        var d = i + W;
        if (CanEnter(c, d) && (K(M[d]) != Kind.Liquid || Rng.F() < .5f))
        {
            Swap(i, d);
            Moving++;
            return;
        }
        if (Rng.F() >= .85f) return;
        var s = Rng.Sign();
        if (CanEnter(c, d + s) && K(M[d + s]) != Kind.Liquid) { Swap(i, d + s); Moving++; }
        else if (CanEnter(c, d - s) && K(M[d - s]) != Kind.Liquid) { Swap(i, d - s); Moving++; }
    }

    private void Liquid(int i, Mat c)
    {
        if (c == Mat.Lava)
        {
            if (LavaReact(i) || Rng.F() < .55f) return;
        }
        else if (c == Mat.Acid && AcidReact(i)) return;
        var d = i + W;
        if (CanEnter(c, d)) { Swap(i, d); Moving++; return; }
        var s = Rng.Sign();
        if (CanEnter(c, d + s)) { Swap(i, d + s); Moving++; return; }
        if (CanEnter(c, d - s)) { Swap(i, d - s); Moving++; return; }
        var disp = c switch { Mat.Water => 4, Mat.Oil => 3, Mat.Lava => 1, _ => 2 };
        for (var side = 0; side < 2; side++)
        {
            var dir = side == 0 ? s : -s;
            var target = -1;
            for (var k = 1; k <= disp; k++)
            {
                var j = i + dir * k;
                var q = M[j];
                if (q != Mat.Empty && K(q) != Kind.Gas) break;
                target = j;
                if (CanEnter(c, j + W)) break;
            }
            if (target < 0) continue;
            Swap(i, target);
            Moving++;
            return;
        }
    }

    private bool LavaReact(int i)
    {
        if (Rng.F() < .004f && M[i - W] == Mat.Empty) Put(i - W, Mat.Fire, 6);
        foreach (var o in Nb)
        {
            var j = i + o;
            var t = M[j];
            if (t == Mat.Water)
            {
                Put(i, Mat.Stone);
                Put(j, Mat.Steam, 40 + Rng.Int(40));
                return true;
            }
            if (t == Mat.Ice) Put(j, Mat.Water);
            else if (Materials.Flammability[(int)t] > 0 && Rng.F() < .25f) Ignite(j);
        }
        return false;
    }

    private bool AcidReact(int i)
    {
        var j = i + Nb[Rng.Int(4)];
        var p = Materials.AcidEats[(int)M[j]];
        if (p <= 0 || Rng.F() >= p || Edge(j)) return false;
        if (Rng.F() < .3f) Put(j, Mat.Smoke, 20);
        else M[j] = Mat.Empty;
        if (Rng.F() >= .4f) return false;
        M[i] = Mat.Empty;
        return true;
    }

    private void Fire(int i)
    {
        for (var n = 0; n < 2; n++)
        {
            var j = i + Nb[Rng.Int(4)];
            var t = M[j];
            if (t == Mat.Water)
            {
                Put(i, Mat.Steam, 30 + Rng.Int(20));
                if (Rng.F() < .3f) Put(j, Mat.Steam, 30);
                return;
            }
            if (t == Mat.Ice) Put(j, Mat.Water);
            else if (Materials.Flammability[(int)t] > 0 && Rng.F() < Materials.Flammability[(int)t]) Ignite(j);
        }
        var l = Life[i] - 1;
        if (l <= 0)
        {
            if (Rng.F() < .35f) M[i] = Mat.Empty;
            else
            {
                M[i] = Mat.Smoke;
                Life[i] = (byte)(20 + Rng.Int(30));
            }
            return;
        }
        Life[i] = (byte)l;
        Moving++;
        var u = i - W;
        if (l > 12)
        {
            // Burning wood or moss stays put and licks flames upward.
            if (M[u] == Mat.Empty && Rng.F() < .25f) Put(u, Mat.Fire, 3 + Rng.Int(5));
        }
        else if (Rng.F() < .5f)
        {
            var s = Rng.Sign();
            var j = M[u] == Mat.Empty ? u : M[u + s] == Mat.Empty ? u + s : -1;
            if (j >= 0) Swap(i, j);
        }
    }

    private void Gas(int i, Mat c)
    {
        if (--Life[i] == 0)
        {
            if (c == Mat.Steam && Rng.F() < .12f) Put(i, Mat.Water);
            else M[i] = Mat.Empty;
            return;
        }
        var u = i - W;
        var s = Rng.Sign();
        var r = Rng.F();
        var j = -1;
        if (r < .6f)
        {
            if (M[u] == Mat.Empty) j = u;
            else if (M[u + s] == Mat.Empty) j = u + s;
        }
        else if (r < .85f && M[i + s] == Mat.Empty) j = i + s;
        if (j < 0) return;
        Swap(i, j);
        Moving++;
    }

    /// <summary>
    /// Blasts a disc. Power 1 is the spark: it breaks dirt, sand, wood and stone but not rock. Power 2
    /// is gunpowder, which breaks rock near its middle. Some of what breaks flies off as debris.
    /// </summary>
    public void Explode(int cx, int cy, float r, int power)
    {
        var r2 = r * r;
        var r0 = (int)MathF.Ceiling(r);
        for (var dy = -r0; dy <= r0; dy++)
        for (var dx = -r0; dx <= r0; dx++)
        {
            float d2 = dx * dx + dy * dy;
            if (d2 > r2) continue;
            var x = cx + dx;
            var y = cy + dy;
            if (x < 2 || y < 2 || x > W - 3 || y > H - 3) continue;
            var j = y * W + x;
            var t = M[j];
            var f = MathF.Sqrt(d2) / r;
            if (t == Mat.Powder) { Ignite(j); continue; }
            if (t == Mat.Rock && !(power > 1 && f < .65f && Rng.F() < .7f)) continue;
            if (t == Mat.Empty || K(t) == Kind.Gas)
            {
                // A flash. A spark's dies at once (FlashLife or less), so digging beside yourself doesn't set you alight.
                if (f < .8f && Rng.F() < .5f) Put(j, Mat.Fire, power > 1 ? 3 + Rng.Int(6) : 2 + Rng.Int(3));
                continue;
            }
            M[j] = Mat.Empty;
            var debris = K(t) == Kind.Liquid ? .6f : power > 1 ? .4f : .28f;
            if (Rng.F() < debris)
            {
                var pm = t switch
                {
                    Mat.Dirt or Mat.Stone or Mat.Rock => Mat.Sand,
                    Mat.Wood or Mat.Moss => Mat.Fire,
                    Mat.Ice => Mat.Water,
                    _ => t,
                };
                var a = MathF.Atan2(dy - .6f, dx != 0 ? dx : Rng.F() - .5f);
                var sp = (1.1f - f) * power * 1.1f + Rng.F() * .5f;
                Add(x, y, MathF.Cos(a) * sp, MathF.Sin(a) * sp - .4f, pm, ParticleMode.Debris);
            }
            else if (f < .7f && Rng.F() < .3f) Put(j, Mat.Fire, power > 1 ? 3 + Rng.Int(5) : 2 + Rng.Int(3));
        }
        for (var k = 0; k < 6 * power; k++)
        {
            var a = Rng.F() * 6.283f;
            var s = .5f + Rng.F() * 1.4f * power;
            Add(cx, cy, MathF.Cos(a) * s, MathF.Sin(a) * s, Mat.Fire, ParticleMode.Spark, 6 + Rng.Int(6));
        }
        Blasts.Add(new Blast(cx, cy, r, power));
    }

    public Particle? Add(float x, float y, float vx, float vy, Mat m, ParticleMode mode, int life = 160)
    {
        if (Particles.Count >= MaxParticles) return null;
        var p = new Particle { X = x, Y = y, VX = vx, VY = vy, Mat = m, Mode = mode, Life = life };
        Particles.Add(p);
        return p;
    }

    /// <summary>Moves debris and sparks. Suck particles fly to (tx, ty).</summary>
    public void UpdateParticles(float tx, float ty)
    {
        foreach (var p in Particles)
        {
            switch (p.Mode)
            {
                case ParticleMode.Suck:
                {
                    var dx = tx - p.X;
                    var dy = ty - p.Y;
                    var d = MathF.Sqrt(dx * dx + dy * dy);
                    if (d < 1.5f || --p.Life <= 0) { p.Dead = true; continue; }
                    p.X += dx / d * 2;
                    p.Y += dy / d * 2;
                    continue;
                }
                case ParticleMode.Spark:
                    p.VY += .04f;
                    p.X += p.VX;
                    p.Y += p.VY;
                    if (--p.Life <= 0 || BlocksAt((int)p.X, (int)p.Y)) p.Dead = true;
                    continue;
            }
            p.VY += .12f;
            var n = (int)MathF.Ceiling(MathF.Max(MathF.Max(MathF.Abs(p.VX), MathF.Abs(p.VY)), .01f));
            for (var s = 0; s < n; s++)
            {
                var nx = p.X + p.VX / n;
                var ny = p.Y + p.VY / n;
                if (nx < 1 || ny < 1 || nx >= W - 1 || ny >= H - 1) { p.Dead = true; break; }
                var hit = (int)ny * W + (int)nx;
                var t = M[hit];
                if ((t != Mat.Empty && K(t) != Kind.Gas) || --p.Life <= 0)
                {
                    Land(p, hit, t);
                    p.Dead = true;
                    break;
                }
                p.X = nx;
                p.Y = ny;
            }
        }
        Particles.RemoveAll(p => p.Dead);
    }

    private void Land(Particle p, int hit, Mat hitMat)
    {
        var j = (int)p.Y * W + (int)p.X;
        if (M[j] != Mat.Empty && K(M[j]) != Kind.Gas) j -= W;
        if (j < 0 || (M[j] != Mat.Empty && K(M[j]) != Kind.Gas)) return;
        Put(j, p.Mat, p.Mat == Mat.Fire ? 8 : 0);
        if (p.Mat == Mat.Fire && Materials.Flammability[(int)hitMat] > 0) Ignite(hit);
    }

    public void ClearGases()
    {
        for (var i = 0; i < N; i++)
            if (K(M[i]) == Kind.Gas) M[i] = Mat.Empty;
        boom.Clear();
        Particles.Clear();
        Blasts.Clear();
    }

    public int Count(Mat m)
    {
        var n = 0;
        for (var i = 0; i < N; i++)
            if (M[i] == m) n++;
        return n;
    }
}
