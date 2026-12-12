using System.Drawing;
using System.Numerics;

namespace Sunstrike.Bits;

/// <summary>A point of light in the world: an explosion, a missile's motor, the afterburners, a flare.</summary>
public struct Light
{
    public float X, Y, Z, I, Rad;
    public Vector3 C;

    public Light(float x, float y, float z, Vector3 c, float i, float rad)
    {
        X = x; Y = y; Z = z; C = c; I = i; Rad = rad;
    }
}

/// <summary>
/// The lit frame. The world is worked out pixel by pixel from the camera into a float buffer where 1 is a
/// full LED, so the sun, lamps and fires can add up past white: sky, sun and stars, the sea as a moving
/// height field, the canyon's walls by ray marching, the harbour city, the cloud sea, the carrier. Every
/// light in the scene shades the surfaces near it and the water mirrors it. Sprites and particles go in
/// on top (with a depth test, so the canyon hides what's behind its walls), then <see cref="Post"/> blooms
/// whatever's brighter than the knee, tone-maps and dithers it into colours for the panel.
/// </summary>
public sealed class Scene
{
    public const int W = 64, H = 64;
    public readonly float[] Fb = new float[W * H * 3];
    public readonly float[] Zb = new float[W * H];
    private readonly byte[] water = new byte[W * H];
    private readonly float[] bl = new float[W * H * 3], bt = new float[W * H * 3];
    public readonly List<Light> Lights = new();

    public Flight F = null!;
    public Look L = null!;
    public Vector3 Amb;
    /// <summary>Lightning, 0..1: lights the whole storm for a few frames.</summary>
    public float Lightning;
    public int Tick;

    private static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

    // ---------- Noise ----------

    public static float Hash(int x, int y, int z)
    {
        var h = (uint)(x * 374761393 + y * 668265263 + z * 1442695041);
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return h / 4294967296f;
    }

    public static float Noise(float x, float y)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float fx = x - ix, fy = y - iy, ux = fx * fx * (3 - 2 * fx), uy = fy * fy * (3 - 2 * fy);
        float a = Hash(ix, iy, 7), b = Hash(ix + 1, iy, 7), c = Hash(ix, iy + 1, 7), d = Hash(ix + 1, iy + 1, 7);
        return a + (b - a) * ux + (c - a) * uy + (a - b - c + d) * ux * uy;
    }

    public static float Fbm(float x, float y) => Noise(x, y) * 0.55f + Noise(x * 2.1f + 5, y * 2.1f) * 0.3f + Noise(x * 4.3f, y * 4.3f + 9) * 0.15f;

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    // ---------- Primitives ----------

    /// <summary>Paints a pixel at depth z, behind anything nearer; a below 1 blends.</summary>
    public void Put(int x, int y, float z, Vector3 c, float a = 1)
    {
        if ((uint)x >= W || (uint)y >= H) return;
        var i = y * W + x;
        if (z > Zb[i]) return;
        var j = i * 3;
        if (a >= 1)
        {
            Fb[j] = c.X; Fb[j + 1] = c.Y; Fb[j + 2] = c.Z;
        }
        else
        {
            Fb[j] += (c.X - Fb[j]) * a; Fb[j + 1] += (c.Y - Fb[j + 1]) * a; Fb[j + 2] += (c.Z - Fb[j + 2]) * a;
        }
    }

    /// <summary>Adds light to a pixel (glows, tracers, beams).</summary>
    public void Add(int x, int y, Vector3 c)
    {
        if ((uint)x >= W || (uint)y >= H) return;
        var j = (y * W + x) * 3;
        Fb[j] += c.X; Fb[j + 1] += c.Y; Fb[j + 2] += c.Z;
    }

    public void Add(float x, float y, Vector3 c) => Add((int)MathF.Floor(x), (int)MathF.Floor(y), c);

    /// <summary>A soft round glow, brightest in the middle.</summary>
    public void Glow(float cx, float cy, float rad, Vector3 c, float k)
    {
        if (rad < 0.7f)
        {
            Add(cx, cy, c * k);
            return;
        }
        var r2 = rad * rad;
        for (var y = (int)MathF.Floor(cy - rad); y <= cy + rad; y++)
        for (var x = (int)MathF.Floor(cx - rad); x <= cx + rad; x++)
        {
            var d2 = ((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy)) / r2;
            if (d2 >= 1) continue;
            var a = (1 - d2) * (1 - d2) * k;
            Add(x, y, c * a);
        }
    }

    public void Line(float x0, float y0, float x1, float y1, Vector3 c, float fadeFrom = 0.4f)
    {
        var n = (int)MathF.Ceiling(MathF.Max(MathF.Abs(x1 - x0), MathF.Abs(y1 - y0)));
        n = Math.Clamp(n, 1, 90);
        for (var k = 0; k <= n; k++)
        {
            var t = k / (float)n;
            Add(Lerp(x0, x1, t), Lerp(y0, y1, t), c * (fadeFrom + (1 - fadeFrom) * t));
        }
    }

    /// <summary>The light falling on a point in the air: ambient, lightning and every light near it.</summary>
    public Vector3 LightAt(float x, float y, float z)
    {
        var o = Amb;
        foreach (var l in Lights)
        {
            float ex = x - l.X, ey = y - l.Y, ez = z - l.Z;
            var k = l.I / (1 + (ex * ex + ey * ey + ez * ez) / (l.Rad * l.Rad)) * 0.45f;
            o += l.C * k;
        }
        return o;
    }

    /// <summary>The fog between the camera and a point this far off.</summary>
    public float FogAt(float dz) => MathF.Pow(MathF.Min(1, dz / L.FogFar), 1.3f) * 0.85f;

    // ---------- The world ----------

    private readonly float[] marchD = new float[96], marchC = new float[96], marchW = new float[96], marchTop = new float[96];
    private int marchN;

    public void World(Flight f, Look look, int tick, float lightning)
    {
        F = f;
        L = look;
        Tick = tick;
        Lightning = lightning;
        Amb = look.Amb + new Vector3(0.9f, 0.95f, 1.3f) * lightning;

        var r = f.CameraRoll;
        float cs = MathF.Cos(r), sn = MathF.Sin(r), hy = f.HorizonY;
        var ground = f.Def.Ground;
        var canyon = ground == Ground.Canyon;
        if (canyon) PrepareMarch(f);
        Thing? arch = null;
        if (canyon)
            foreach (var t in f.Things)
                if (t.Kind == Kind.Arch && t.Z - f.T > 1.5f && (arch == null || t.Z < arch.Z)) arch = t;

        for (var y = 0; y < H; y++)
        for (var x = 0; x < W; x++)
        {
            float dx = x + 0.5f - 32, dy = y + 0.5f - hy;
            var px = dx * cs - dy * sn;
            var py = dx * sn + dy * cs;
            if (look.Curve) py -= px * px * 0.0045f;
            var i = y * W + x;
            var j = i * 3;
            water[i] = 0;
            Zb[i] = 1e9f;

            var hit = false;
            float wx = 0, wy = 0, wz = 0, dz = 0, nx = 0, ny = 1, nz = 0;
            Vector3 col = default;

            if (canyon)
            {
                var dzf = py > 0.2f ? f.Alt * Flight.F / py : 1e9f;
                var wall = MarchWalls(f, px, py, dzf);
                if (wall > 0)
                {
                    dz = wall;
                    wx = f.X + px * dz / Flight.F; wy = f.Alt - py * dz / Flight.F; wz = f.T + dz;
                    var left = wx < Flight.CanyonX(wz);
                    nx = left ? 1 : -1; ny = 0;
                    col = WallColour(wy, wz, left);
                    hit = true;
                }
                else if (dzf < 600)
                {
                    dz = dzf; wx = f.X + px * dz / Flight.F; wy = 0; wz = f.T + dz;
                    col = wz < f.SeaFromZ ? CanyonFloor(wx, wz) : wz < f.SeaFromZ + 10 ? Beach(wz - f.SeaFromZ) : Sea(px, py, wx, wz, dz, i);
                    hit = true;
                }
                // An arch across the canyon: its near face, wherever the ray meets it before anything else.
                if (arch != null)
                {
                    var adz = arch.Z - f.T;
                    if (adz < (hit ? dz : 1e9f))
                    {
                        float ax = f.X + px * adz / Flight.F, ay = f.Alt - py * adz / Flight.F;
                        if (MathF.Abs(ax - arch.X) < Flight.CanyonHalf(arch.Z) + 0.5f && ay > Flight.ArchUnder(arch, ax) && ay < Flight.WallH)
                        {
                            dz = adz; wx = ax; wy = ay; wz = arch.Z;
                            nx = 0; ny = 0; nz = -1;
                            var under = ay < Flight.ArchUnder(arch, ax) + 1.2f;
                            var band = Fbm(ay * 0.3f, ax * 0.05f) > 0.55f ? look.Rock2 : look.Rock;
                            col = band * (Amb * 1.3f + look.Key * 0.55f) * (under ? 0.55f : 1);
                            hit = true;
                        }
                    }
                }
            }
            else if (py > 0.35f)
            {
                dz = f.Alt * Flight.F / py; wx = f.X + px * dz / Flight.F; wy = 0; wz = f.T + dz;
                hit = true;
                if (wz >= f.SeaFromZ || ground is Ground.Sea or Ground.Ice) col = Sea(px, py, wx, wz, dz, i);
                else if (ground == Ground.City) col = City(wx, wz, dz, i);
                else col = CloudSea(wx, wz);
                if (f.CarrierOn) col = CarrierPixel(f, wx, wz, col);
            }

            if (hit)
            {
                foreach (var l in Lights)
                {
                    float ex = wx - l.X, ey = wy - l.Y, ez = wz - l.Z;
                    var d2 = ex * ex + ey * ey + ez * ez;
                    var ndl = MathF.Max(0, -(ex * nx + ey * ny + ez * nz) / MathF.Sqrt(d2 + 0.01f)) * 0.7f + 0.3f;
                    col += l.C * (l.I * ndl / (1 + d2 / (l.Rad * l.Rad)) * 0.35f);
                }
                var fog = FogAt(dz);
                col = Vector3.Lerp(col, look.Haze, fog);
                Fb[j] = col.X; Fb[j + 1] = col.Y; Fb[j + 2] = col.Z;
                Zb[i] = dz;
                continue;
            }

            col = SkyPixel(f, px, py);
            Fb[j] = col.X; Fb[j + 1] = col.Y; Fb[j + 2] = col.Z;
        }

        Reflections(f);
    }

    private Vector3 SkyAt(float t)
    {
        var st = L.Sky;
        for (var k = 1; k < st.Length; k++)
            if (t <= st[k].T)
                return Vector3.Lerp(st[k - 1].C, st[k].C, (t - st[k - 1].T) / (st[k].T - st[k - 1].T));
        return st[^1].C;
    }

    private Vector3 SkyPixel(Flight f, float px, float py)
    {
        var look = L;
        var e = -py;
        var col = SkyAt(Math.Clamp(e / 36, 0, 1));
        if (look.Storm)
        {
            // Rolling storm cloud that flares from inside when the lightning goes.
            var n = Fbm(px * 0.05f + f.X * 0.01f + Tick * 0.0015f, e * 0.09f - Tick * 0.0005f);
            col *= 0.15f + n * n * 2.4f + Lightning * (0.8f + n * 2.2f) * (e < 30 ? 1 : 0.6f);
        }
        if (look.Stars && e > 10)
        {
            var h = Hash((int)MathF.Floor(px + f.X * 0.05f), (int)MathF.Floor(py), 3);
            if (h < 0.012f)
            {
                var tw = 0.4f + 0.3f * MathF.Sin(Tick * 0.1f + h * 900);
                col += new Vector3(tw, tw, tw * 1.1f);
            }
        }
        if (look.Aurora && e > 4)
        {
            // Curtains: a sharp lower hem folding along the sky, fine vertical rays, magenta at the top.
            var u = px + f.X * 0.12f;
            var fold = Math.Clamp((Noise(u * 0.045f + Tick * 0.003f, 2) - 0.35f) * 3.3f, 0, 1);
            var hem = 9 + 7 * Noise(u * 0.03f, Tick * 0.002f + 4);
            var prof = e < hem ? MathF.Exp(-((hem - e) / 1.1f) * ((hem - e) / 1.1f)) : MathF.Exp(-(e - hem) / 8);
            var rays = 0.55f + 0.45f * MathF.Sin(u * 1.6f + 6 * Noise(u * 0.08f, Tick * 0.01f));
            float a = prof * rays * fold * 0.75f, hi = Math.Clamp((e - hem - 4) / 10, 0, 1);
            col += new Vector3(a * (0.06f + hi * 0.4f), a * (0.9f - hi * 0.7f), a * (0.35f + hi * 0.3f));
        }
        if (look.Sun is { } sun)
        {
            var d = MathF.Sqrt((px - sun.Px) * (px - sun.Px) + (py - sun.Py) * (py - sun.Py));
            var striped = sun.Bands && py > sun.Py + 0.6f && ((int)MathF.Floor(py * 1.3f + 40)) % 2 == 0;
            if (d < sun.R && !striped) col = Vector3.Lerp(sun.Top, sun.Low, Math.Clamp((py - sun.Py + sun.R) / (sun.R * 2), 0, 1));
            else if (d < sun.GlowR)
            {
                var g = (1 - d / sun.GlowR) * (1 - d / sun.GlowR);
                col += sun.Glow * (g * 0.75f);
            }
        }
        if (look.Ridge is { } ridgeInk)
        {
            var u = px + f.X * 0.25f;
            var ridge = 1.6f + 1.8f * MathF.Sin(u * 0.11f) + 1.2f * MathF.Sin(u * 0.27f + 1.3f) + 0.8f * MathF.Sin(u * 0.05f + 4);
            if (ridge > 0 && e < ridge) col = ridgeInk + (e > ridge - 0.9f ? look.Haze * 0.5f : Vector3.Zero);
        }
        if (f.Def.Ground == Ground.City && e < 6)
        {
            // The far shore: dark towers with lit windows and blinking red beacons.
            var u = (int)MathF.Floor(px + f.X * 0.2f);
            var hgt = 1 + Hash(u >> 1, 0, 11) * 5;
            if (e < hgt)
            {
                col = new Vector3(0.03f, 0.025f, 0.05f);
                if (Hash(u, (int)MathF.Floor(e * 1.5f), 12) < 0.16f) col += new Vector3(0.9f, 0.65f, 0.35f);
                if (e > hgt - 1 && Hash(u >> 1, 1, 13) < 0.2f && Tick % 40 < 20) col += new Vector3(1.6f, 0.1f, 0.1f);
            }
        }
        return col;
    }

    private Vector3 Sea(float px, float py, float wx, float wz, float dz, int i)
    {
        var look = L;
        // Waves as a height field: their slope tilts the light, so the swell reads as water.
        float w1 = MathF.Sin(wz * 0.55f + wx * 0.12f + Tick * 0.06f), w2 = MathF.Sin(wz * 0.23f - wx * 0.31f - Tick * 0.045f);
        var slope = (w1 * 0.6f + w2 * 0.4f) * MathF.Max(0, 1 - dz / 260);
        var t = Math.Clamp(1 - dz / 180, 0, 1);
        var col = Vector3.Lerp(look.SeaFar, look.SeaNear, t) * (1 + slope * (look.Storm ? 0.9f : 0.45f)) + Amb * 0.08f;
        water[i] = 1;
        if (dz < 110 && Hash((int)MathF.Floor(wx / 2.5f), (int)MathF.Floor(wz / 2.5f), 1) < 0.04f && w1 > 0.4f)
        {
            var k = 0.35f * (1 - dz / 110);
            col += new Vector3(k * 0.8f, k * 0.8f, k);
        }
        if (F.Def.Ground == Ground.Ice && wz < F.SeaFromZ)
        {
            var n = Fbm(wx * 0.05f, wz * 0.03f);
            if (n > 0.6f)
            {
                water[i] = 0;
                var edge = n < 0.63f ? 1.3f : 1;
                return (Amb + look.Key * 0.5f) * ((0.55f + (n - 0.6f)) * edge);
            }
        }
        // The sun's path across the water, breaking up on the swell.
        if (look.Sun is { } sun && look.Glint is { } glint)
        {
            var width = 0.9f + py * 0.25f;
            var off = MathF.Abs(px - sun.Px + slope * 2.5f);
            if (off < width)
            {
                var sp = Hash((int)MathF.Floor(wx * 1.5f), (int)MathF.Floor(wz / 2), Tick / 5);
                col += glint * ((1 - off / width) * (sp < 0.22f ? 1.6f : 0.25f) * MathF.Max(0.25f, 1 - py * 0.03f));
            }
        }
        if (Lightning > 0.05f) col += new Vector3(0.6f, 0.65f, 0.9f) * (Lightning * (0.25f + slope * 0.2f));
        return col;
    }

    private Vector3 City(float wx, float wz, float dz, int i)
    {
        var river = Flight.RiverX(wz);
        if (MathF.Abs(wx - river) < 10)
        {
            water[i] = 1;
            var ripple = 0.5f + 0.5f * MathF.Sin(wz * 0.8f + Tick * 0.1f);
            var c = new Vector3(0.02f + 0.03f * ripple, 0.025f + 0.03f * ripple, 0.06f + 0.05f * ripple);
            if (MathF.Abs(wx - river) > 9.2f && ((int)MathF.Floor(wz)) % 3 == 0) c += new Vector3(1.3f, 0.8f, 0.3f);
            return c;
        }
        float bx = ((wx % 14) + 14) % 14, bz = ((wz % 14) + 14) % 14;
        if (bx < 2.2f || bz < 2.2f)
        {
            // Streets, with sodium pools under the lamps.
            var lamp = (bx < 2.2f ? MathF.Abs(bz - 7) : MathF.Abs(bx - 7)) < 1.2f;
            var k = lamp ? 0.85f : 0.1f;
            return new Vector3(0.9f * k, 0.48f * k, 0.16f * k);
        }
        int cxi = (int)MathF.Floor(wx / 14), czi = (int)MathF.Floor(wz / 14);
        var tone = 0.04f + Hash(cxi, czi, 4) * 0.05f;
        var col = new Vector3(tone, tone, tone * 1.3f) + Amb * 0.18f;
        var h = Hash((int)MathF.Floor(wx / 1.6f), (int)MathF.Floor(wz / 1.6f), 5);
        if (h < 0.05f && dz < 200) col += new Vector3(0.7f, 0.55f, 0.32f);
        else if (h > 0.995f && Tick % 50 < 25) col += new Vector3(2, 0.1f, 0.1f);
        return col;
    }

    private Vector3 CloudSea(float wx, float wz)
    {
        float u = wx * 0.018f, v = wz * 0.012f + Tick * 0.0004f;
        float n = Fbm(u, v), n2 = Fbm(u + 0.15f, v);
        var lit = Math.Clamp(0.55f + (n2 - n) * 9 * L.KeyX + n * 0.6f, 0, 1.4f);
        return (Amb * 1.1f + L.Key * (lit * 0.5f)) * (0.22f + 0.45f * n);
    }

    private Vector3 Beach(float into)
    {
        var wet = Math.Clamp(into / 10, 0, 1);
        return Vector3.Lerp(L.Sand, L.SeaNear * 2, wet) * (Amb * 1.3f + L.Key * 0.9f);
    }

    private Vector3 CanyonFloor(float wx, float wz)
    {
        float c0 = Flight.CanyonX(wz), w0 = Flight.CanyonHalf(wz);
        // The sun is to the right: the right wall's shadow lies along that side of the floor.
        var shadow = c0 + w0 - wx < 15 ? 0.25f : 1;
        var dune = 0.75f + 0.25f * MathF.Sin(wz * 0.35f + Noise(wx * 0.2f, wz * 0.05f) * 4);
        var bed = MathF.Abs(wx - c0 - 3 * MathF.Sin(wz * 0.03f)) < 2.2f ? 0.55f : 1;
        return L.Sand * (Amb * 1.3f + L.Key * (shadow * 0.9f)) * (dune * bed);
    }

    private Vector3 WallColour(float wy, float wz, bool left)
    {
        // Rock strata, cracks, and a lit lip along the top; the left wall faces the sun.
        var strata = Fbm(wy * 0.3f, wz * 0.015f);
        var rock = strata > 0.55f ? L.Rock2 : L.Rock;
        var crack = Hash((int)MathF.Floor(wz * 0.7f), (int)MathF.Floor(wy * 0.5f), left ? 1 : 2) < 0.12f ? 0.55f : 1;
        var top = Flight.WallH;
        var lip = wy > top - 2.5f ? 1.5f : 1;
        var sun = left ? 1f : 0;
        return rock * (Amb * 1.3f + L.Key * (sun * (0.55f + 0.45f * strata))) * (crack * lip);
    }

    /// <summary>The march's steps are the same for every ray, so the canyon is looked up once a frame.</summary>
    private void PrepareMarch(Flight f)
    {
        var d = 1.5f;
        marchN = 0;
        while (d < 480 && marchN < marchD.Length)
        {
            var z = f.T + d;
            marchD[marchN] = d;
            marchC[marchN] = Flight.CanyonX(z);
            marchW[marchN] = Flight.CanyonHalf(z);
            // The walls drop away at the canyon's mouth.
            marchTop[marchN] = Flight.WallH * Math.Clamp((f.SeaFromZ - z) / 30, 0, 1);
            marchN++;
            d += MathF.Max(0.8f, d * 0.07f);
        }
    }

    private float WallTop(float z) => Flight.WallH * Math.Clamp((F.SeaFromZ - z) / 30, 0, 1);

    private float MarchWalls(Flight f, float px, float py, float dzf)
    {
        for (var k = 0; k < marchN; k++)
        {
            var d = marchD[k];
            if (d >= dzf) return 0;
            float ax = f.X + px * d / Flight.F, ay = f.Alt - py * d / Flight.F;
            if (ay < marchTop[k] && MathF.Abs(ax - marchC[k]) > marchW[k])
            {
                float a = k > 0 ? marchD[k - 1] : 1.5f, b = d;
                for (var s = 0; s < 5; s++)
                {
                    var m = (a + b) / 2;
                    var z = f.T + m;
                    float mx = f.X + px * m / Flight.F, my = f.Alt - py * m / Flight.F;
                    if (my < WallTop(z) && MathF.Abs(mx - Flight.CanyonX(z)) > Flight.CanyonHalf(z)) b = m;
                    else a = m;
                }
                return b;
            }
        }
        return 0;
    }

    private Vector3 CarrierPixel(Flight f, float wx, float wz, Vector3 sea)
    {
        float lx = wx - f.CarrierX, lz = wz - f.CarrierZ, ax = MathF.Abs(lx);
        var foam = new Vector3(0.6f, 0.6f, 0.72f);
        if (lz < -2 && lz > -90 && ax < 1.6f + -lz * 0.05f)
            return Hash((int)MathF.Floor(wx * 2), (int)MathF.Floor(wz), Tick / 8) < 0.45f ? Vector3.Lerp(sea, foam, 0.55f) : sea;
        if (lz < -2 || lz > Flight.DeckLen + 2 || ax > Flight.DeckHalf + 1.6f) return sea;
        var lit = Amb * 1.4f + L.Key * 0.5f;
        if (ax > Flight.DeckHalf || lz < 0 || lz > Flight.DeckLen) return new Vector3(0.14f, 0.14f, 0.18f) * lit;
        // The deck: a dashed centre line, landing marks near the stern, edge lights chasing toward the bow.
        if (ax < 0.35f && ((int)MathF.Floor(lz / 3)) % 2 == 0) return new Vector3(1.1f, 1.1f, 1.1f);
        if (lz is > 3 and < 10 && ax is > 2f and < 4.5f) return new Vector3(0.78f, 0.78f, 0.82f) * (lit * 1.2f + Vector3.One * 0.3f);
        if (ax > Flight.DeckHalf - 0.55f && ((int)MathF.Floor(lz)) % 4 == 0)
            return ((int)MathF.Floor(lz / 4) - Tick / 4) % 6 == 0 ? new Vector3(2.4f, 2.0f, 0.9f) : new Vector3(1.4f, 0.7f, 0.15f);
        return new Vector3(0.26f, 0.27f, 0.31f) * lit;
    }

    /// <summary>Water mirrors the lights over it: a stretched, rippling glint under each one.</summary>
    private void Reflections(Flight f)
    {
        foreach (var l in Lights)
        {
            if (!f.Project(l.X, -l.Y, l.Z, out var sx, out var sy, out var dz)) continue;
            var k = MathF.Min(1.6f, l.I * 6 / MathF.Max(6, dz));
            for (var yy = (int)MathF.Floor(sy - 5); yy <= sy + 5; yy++)
            for (var xx = (int)MathF.Floor(sx - 2); xx <= sx + 2; xx++)
            {
                if ((uint)xx >= W || (uint)yy >= H || water[yy * W + xx] == 0) continue;
                var ripple = 0.55f + 0.45f * MathF.Sin(yy * 2.1f + Tick * 0.4f + xx);
                var a = k * MathF.Exp(-(xx - sx) * (xx - sx) / 1.2f - (yy - sy) * (yy - sy) / 9) * ripple;
                Add(xx, yy, l.C * a);
            }
        }
    }

    // ---------- Post ----------

    private void Blur(float[] src, float[] dst, int dx, int dy)
    {
        for (var y = 0; y < H; y++)
        for (var x = 0; x < W; x++)
        {
            float r = 0, g = 0, b = 0;
            for (var t = -2; t <= 2; t++)
            {
                int xx = Math.Clamp(x + t * dx, 0, W - 1), yy = Math.Clamp(y + t * dy, 0, H - 1), j = (yy * W + xx) * 3;
                var wt = t == 0 ? 6 : t is -1 or 1 ? 4 : 1;
                r += src[j] * wt; g += src[j + 1] * wt; b += src[j + 2] * wt;
            }
            var o = (y * W + x) * 3;
            dst[o] = r / 16; dst[o + 1] = g / 16; dst[o + 2] = b / 16;
        }
    }

    /// <summary>Bloom over the knee, a soft-knee tone map and a Bayer dither, into colours for the panel.</summary>
    public void Post(Color[] dst, float exposure)
    {
        const int n = W * H * 3;
        for (var i = 0; i < n; i++)
        {
            var v = Fb[i] - 0.72f;
            bl[i] = v > 0 ? v : 0;
        }
        for (var k = 0; k < 2; k++)
        {
            Blur(bl, bt, 1, 0);
            Blur(bt, bl, 0, 1);
        }
        Span<int> o = stackalloc int[3];
        for (var y = 0; y < H; y++)
        for (var x = 0; x < W; x++)
        {
            var p = y * W + x;
            var j = p * 3;
            var dth = (Bayer[(y & 3) * 4 + (x & 3)] - 7.5f) / 16 * 2.2f;
            for (var c = 0; c < 3; c++)
            {
                var v = (Fb[j + c] + bl[j + c] * 0.9f) * exposure;
                if (v > 0.78f) v = 0.78f + 0.22f * (1 - MathF.Exp(-(v - 0.78f) * 2.8f));
                o[c] = Math.Clamp((int)MathF.Round(v * 255 + dth), 0, 255);
            }
            dst[p] = Color.FromArgb(o[0], o[1], o[2]);
        }
    }
}
