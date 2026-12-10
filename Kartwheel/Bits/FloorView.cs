namespace Kartwheel.Bits;

/// <summary>Where the camera sits for a view of a given height.</summary>
public readonly record struct ViewSpec(int Height, int Horizon, float Focal, float CamHeight, float CamBack)
{
    public static readonly ViewSpec Full = new(64, 18, 44, 6.5f, 10);
    public static readonly ViewSpec Half = new(32, 8, 36, 5, 10);
    public bool Big => Height == 64;
}

/// <summary>
/// The chase view: a sky that turns with the camera, then a flat floor where each pixel reads one
/// texel (the old Mode 7 trick), then everything standing on it as sprites scaled by distance,
/// drawn far to near. Night tracks and Blackout light only a headlight cone and what glows.
/// </summary>
public static class FloorView
{
    private static readonly Dictionary<int, Dictionary<char, int>> KartPals = new();
    private static readonly Dictionary<char, int> TreePal = new() { ['g'] = Pal.Rgb(30, 96, 44), ['G'] = Pal.Rgb(60, 150, 66), ['t'] = Pal.Rgb(96, 64, 36), ['w'] = Pal.Rgb(200, 210, 225) };
    private static readonly Dictionary<char, int> PinePal = new() { ['g'] = Pal.Rgb(24, 70, 50), ['G'] = Pal.Rgb(40, 100, 70), ['t'] = Pal.Rgb(80, 56, 36), ['w'] = Pal.Rgb(200, 214, 232) };
    private static readonly Dictionary<char, int> RockPal = new() { ['r'] = Pal.Rgb(60, 44, 40), ['R'] = Pal.Rgb(110, 80, 64), ['w'] = Pal.Rgb(255, 150, 40) };
    private static readonly Dictionary<char, int> SpirePal = new() { ['r'] = Pal.Rgb(46, 50, 64), ['R'] = Pal.Rgb(80, 86, 104), ['w'] = Pal.Rgb(255, 230, 80) };
    private static readonly Dictionary<char, int> LampPal = new() { ['L'] = Pal.Rgb(255, 220, 140), ['t'] = Pal.Rgb(70, 70, 90) };
    private static readonly Dictionary<char, int> PostPal = new() { ['w'] = Pal.Rgb(230, 230, 230), ['t'] = Pal.Rgb(110, 80, 50) };
    private static readonly Dictionary<char, int> PylonPal = new() { ['o'] = Pal.Rgb(255, 91, 31) };
    private static readonly Dictionary<char, int> PillarPal = new() { ['o'] = Pal.Rgb(90, 60, 38), ['O'] = Pal.Rgb(255, 150, 40) };
    private static readonly Dictionary<char, int> ShotPal = new() { ['c'] = Pal.Rgb(40, 220, 255), ['w'] = Pal.Rgb(230, 255, 255) };
    private static readonly Dictionary<char, int> WaspPal = new() { ['w'] = Pal.Rgb(220, 240, 255), ['y'] = Pal.Rgb(255, 200, 30), ['k'] = Pal.Rgb(30, 24, 20) };
    private static readonly Dictionary<char, int> SlickPal = new() { ['o'] = Pal.Rgb(52, 26, 70), ['O'] = Pal.Rgb(150, 90, 200) };
    private static readonly Dictionary<char, int> ShadePal = new() { ['s'] = Pal.Rgb(20, 10, 10) };
    private static readonly int[] SparkColors = { Pal.Rgb(160, 160, 160), Pal.Rgb(255, 220, 40), Pal.Rgb(255, 110, 30), Pal.Rgb(255, 255, 255) };

    private struct Sprite
    {
        public float Dep, Sx, Sy, Px, Lat;
        public Art Art;
        public Dictionary<char, int> Pal;
        public bool Flip, Glows, Ghost;
        public Kart? Kart;
    }

    private static readonly List<Sprite> Sprites = new();
    private static readonly float[] RowZ = new float[64];
    private static readonly Random Jitter = new(5);

    public static Dictionary<char, int> KartPal(int body)
    {
        lock (KartPals)
        {
            if (!KartPals.TryGetValue(body, out var p)) KartPals[body] = p = Art.KartPal(body);
            return p;
        }
    }

    /// <summary>Draws <paramref name="race"/> as seen from behind <paramref name="k"/>.</summary>
    public static void Draw(Canvas c, ViewSpec v, Race race, Kart k, int frame)
    {
        lock (Sprites) DrawLocked(c, v, race, k, frame);
    }

    private static void DrawLocked(Canvas c, ViewSpec v, Race race, Kart k, int frame)
    {
        var t = race.Track;
        var th = t.Theme;
        float a = k.CamAng, fx = MathF.Cos(a), fy = MathF.Sin(a), rx = -fy, ry = fx;
        float cx = k.X - fx * v.CamBack, cy = k.Y - fy * v.CamBack;
        int hz = v.Horizon, vh = v.Height;
        var px = c.Px;

        // How dark: night tracks and a Blackout light only the headlight cone and what glows.
        var ambient = 1f;
        if (th.Night) ambient = .24f;
        if (k.Dark > 0) ambient = Math.Min(ambient, .1f);
        if (race.Flash > 0) ambient = Math.Max(ambient, race.Flash % 5 > 1 ? .7f : .35f);
        var dark = ambient < 1f;

        DrawSky(c, v, race, a, frame);

        var haze = th.Haze;
        var tide = race.TideIn;
        var tideSoon = race.TideComing;
        for (var r = hz + 1; r < vh; r++)
        {
            float z = v.CamHeight * v.Focal / (r - hz), bx = cx + fx * z, by = cy + fy * z, s = z / v.Focal;
            RowZ[r] = z;
            var fog = Math.Clamp((z - 90) / 240f, 0, 1);
            var coneHalf = 2f + z * .38f;
            var coneLight = Math.Clamp(1.05f - z / 70f, 0, 1);
            for (var col = 0; col < 64; col++)
            {
                var o = (col - 31.5f) * s;
                float wx = bx + rx * o, wy = by + ry * o;
                int tex;
                if (wx >= 0 && wy >= 0 && wx < Track.Size && wy < Track.Size)
                {
                    var j = (int)wy * Track.Size + (int)wx;
                    tex = t.Tex[j];
                    if ((tex & Pal.Live) != 0) tex = LiveColor(t.Surf[j], tex, (int)wx, (int)wy, frame, tide, tideSoon);
                }
                else tex = OutsideColor(t, (int)MathF.Floor(wx), (int)MathF.Floor(wy), frame);
                var rgb = tex & Pal.RgbMask;
                if (dark && (tex & Pal.Glow) == 0)
                {
                    var light = ambient;
                    if (Math.Abs(o) < coneHalf) light = Math.Max(light, coneLight * (k.Dark > 0 ? .8f : 1f));
                    if (light < 1) rgb = Pal.Scale(rgb, light);
                }
                if (fog > 0) rgb = Pal.Mix(rgb, haze, fog);
                px[r * 64 + col] = rgb;
            }
        }

        CollectSprites(v, race, k, cx, cy, fx, fy, rx, ry, frame);
        foreach (var sp in Sprites) DrawSprite(c, v, sp, race, frame, dark, ambient);
    }

    private static int LiveColor(Surface s, int tex, int x, int y, int frame, bool tide, bool tideSoon)
    {
        switch (s)
        {
            case Surface.Pad:
                return (((tex & 3) + frame / 4) & 1) == 1 ? Pal.Rgb(255, 150, 20) | Pal.Glow : Pal.Rgb(255, 224, 70) | Pal.Glow;
            case Surface.Lava:
                var p = (MathF.Sin(frame * .08f + x * .11f + y * .05f) + 1) / 2;
                return Pal.Mix(Pal.Rgb(170, 30, 0), Pal.Rgb(255, 160, 40), p) | Pal.Glow;
            case Surface.Water:
                return Water(x, y, frame);
            case Surface.Shortcut:
                if (tide) return Water(x, y, frame);
                if (tideSoon) return (x + y + frame / 3) % 9 == 0 ? Pal.Rgb(90, 170, 210) : Pal.Rgb(120, 104, 74);
                return tex & Pal.RgbMask;
            default:
                return tex & Pal.RgbMask;
        }
    }

    private static int Water(int x, int y, int frame)
    {
        var w = MathF.Sin((x + y) * .3f + frame * .1f) + MathF.Sin(x * .17f - frame * .07f);
        return w > 1.4f ? Pal.Rgb(120, 190, 220) : Pal.Rgb(30 + (int)(w * 6), 100 + (int)(w * 10), 150 + (int)(w * 10));
    }

    private static int OutsideColor(Track t, int x, int y, int frame) => t.Def.Key switch
    {
        "tide" => Water(x, y, frame),
        "grid" => (x & 15) == 0 || (y & 15) == 0 ? Pal.Rgb(18, 30, 90) | Pal.Glow : 0,
        "glass" => Pal.Rgb(96, 60, 130),
        "bowl" => ((x >> 2) + (y >> 2) & 1) == 1 ? Pal.Rgb(70, 46, 30) : Pal.Rgb(90, 60, 38),
        _ => ((x + y) >> 3 & 1) == 1 ? t.Theme.Ground1 : t.Theme.Ground2,
    };

    // ---------- Sky ----------

    private static void DrawSky(Canvas c, ViewSpec v, Race race, float a, int frame)
    {
        var th = race.Track.Theme;
        int hz = v.Horizon;
        var px = c.Px;
        var flash = race.Flash > 0 && race.Flash % 5 > 1;
        for (var r = 0; r <= hz; r++)
        {
            var s = Pal.Mix(th.Sky0, th.Sky1, MathF.Pow(r / (float)hz, 2));
            if (flash) s = Pal.Mix(s, Pal.Rgb(190, 190, 220), .5f);
            for (var col = 0; col < 64; col++) px[r * 64 + col] = s;
        }
        var sc = hz / 18f;
        for (var col = 0; col < 64; col++)
        {
            var an = a + MathF.Atan((col - 31.5f) / v.Focal);
            switch (th.Skyline)
            {
                case Skyline.Hills:
                {
                    var h1 = (int)Math.Max(0, (4 + 2.4f * MathF.Sin(an * 3) + 1.4f * MathF.Sin(an * 7 + 1) + .8f * MathF.Sin(an * 13 + 2)) * sc);
                    var h2 = (int)Math.Max(0, (1.5f + 1.2f * MathF.Sin(an * 5 + 3) + .8f * MathF.Sin(an * 11)) * sc);
                    Column(px, col, hz, h1, th.Hill1, Pal.Mix(th.Hill1, Pal.Rgb(255, 255, 255), .3f));
                    Column(px, col, hz, h2, th.Hill2, th.Hill2);
                    break;
                }
                case Skyline.Volcano:
                {
                    var cone = 10 - Math.Abs(Track.Wrap(an - 1.2f)) * 9;
                    var h1 = (int)Math.Max(0, Math.Max(cone, 2 + 1.5f * MathF.Sin(an * 6) + MathF.Sin(an * 11)) * sc);
                    var top = cone > 8.5f && frame / 6 % 3 != 0 ? Pal.Rgb(255, 120, 30) : th.Hill1;
                    Column(px, col, hz, h1, th.Hill1, top);
                    break;
                }
                case Skyline.Peaks:
                {
                    var saw = MathF.Abs(((an * 2.2f % 1) + 1) % 1 - .5f) * 2;
                    var h1 = (int)Math.Max(0, (2 + (1 - saw) * 7 + MathF.Sin(an * 5) * 1.5f) * sc);
                    Column(px, col, hz, h1, th.Hill1, Pal.Rgb(230, 236, 246));
                    var h2 = (int)Math.Max(0, (1 + MathF.Sin(an * 9 + 2) * 1.2f) * sc);
                    Column(px, col, hz, h2, th.Hill2, th.Hill2);
                    break;
                }
                case Skyline.City:
                {
                    var b = (int)MathF.Floor(an * 14);
                    var hash = (b * 7919 ^ b >> 3) & 255;
                    var h = (int)((2 + hash % 9) * sc);
                    for (var r = hz - h; r <= hz; r++)
                    {
                        if (r < 0) continue;
                        var lit = (r + col) % 3 == 0 && (hash + r) % 4 == 0;
                        px[r * 64 + col] = lit ? ((hash & 1) == 1 ? Pal.Rgb(255, 80, 170) : Pal.Rgb(255, 220, 120)) : th.Hill1;
                    }
                    break;
                }
                case Skyline.Spires:
                {
                    var spike = MathF.Max(0, MathF.Sin(an * 9) * MathF.Sin(an * 4 + 1));
                    var h1 = (int)((1 + spike * spike * 11) * sc);
                    Column(px, col, hz, h1, th.Hill1, th.Hill2);
                    break;
                }
                case Skyline.Void:
                    px[hz * 64 + col] = Pal.Rgb(255, 91, 31);
                    if (hz > 0) px[(hz - 1) * 64 + col] = Pal.Rgb(70, 24, 10);
                    break;
            }
        }
        if (flash && th.Skyline == Skyline.Spires)
        {
            // A fork of lightning, somewhere in view.
            var x = 8 + race.Tick * 37 % 48;
            for (var y = 0; y < hz - 2; y++)
            {
                x += (race.Tick + y) * 13 % 3 - 1;
                if ((uint)x < 64) px[y * 64 + x] = Pal.Rgb(255, 250, 200);
            }
        }
    }

    private static void Column(int[] px, int col, int hz, int h, int body, int top)
    {
        for (var r = hz - h; r <= hz; r++)
            if (r >= 0) px[r * 64 + col] = r == hz - h ? top : body;
    }

    // ---------- Sprites ----------

    private static void CollectSprites(ViewSpec v, Race race, Kart me, float cx, float cy, float fx, float fy, float rx, float ry, int frame)
    {
        Sprites.Clear();
        void Add(float x, float y, Art art, Dictionary<char, int> pal, float width, float lift, bool flip = false, Kart? kart = null, bool glows = false, bool ghost = false, float near = 1.5f)
        {
            float dx = x - cx, dy = y - cy, dep = dx * fx + dy * fy;
            if (dep < near || dep > 300) return;
            float sc = v.Focal / dep, lat = dx * rx + dy * ry, sx = 31.5f + lat * sc;
            if (sx < -40 || sx > 104) return;
            Sprites.Add(new Sprite { Dep = dep, Sx = sx, Sy = v.Horizon + v.CamHeight * sc - lift * sc, Px = width * sc / art.W, Lat = lat, Art = art, Pal = pal, Flip = flip, Kart = kart, Glows = glows, Ghost = ghost });
        }

        var track = race.Track;
        // Scenery right by the camera would fill the screen, so it isn't drawn until it's a little way off.
        const float decorNear = 7;
        foreach (var d in track.Decor)
        {
            switch (d.Kind)
            {
                case DecorKind.Tree: Add(d.X, d.Y, Art.Tree, TreePal, d.Size, 0, near: decorNear); break;
                case DecorKind.Pine: Add(d.X, d.Y, Art.Pine, PinePal, d.Size, 0, near: decorNear); break;
                case DecorKind.Palm: Add(d.X, d.Y, Art.Palm, TreePal, d.Size, 0, near: decorNear); break;
                case DecorKind.Post: Add(d.X, d.Y, Art.Post, PostPal, .7f, 0, near: decorNear); break;
                case DecorKind.Rock: Add(d.X, d.Y, Art.RockArt, RockPal, d.Size, 0, near: decorNear); break;
                case DecorKind.Lamp: Add(d.X, d.Y, Art.Lamp, LampPal, 1.4f, 0, glows: true, near: decorNear); break;
                case DecorKind.Spire: Add(d.X, d.Y, Art.Spire, SpirePal, d.Size, 0, near: decorNear); break;
                case DecorKind.Pylon: Add(d.X, d.Y, Art.Pylon, PylonPal, 1.2f, 0, glows: true, near: decorNear); break;
                case DecorKind.Pillar: Add(d.X, d.Y, Art.Pillar, PillarPal, d.Size * 2, 0, glows: true, near: 12); break;
            }
        }
        var hue = frame * 6;
        var cratePal = new Dictionary<char, int>
        {
            ['x'] = Pal.Rgb(128 + (int)(120 * MathF.Sin(hue * MathF.PI / 180)), 128 + (int)(120 * MathF.Sin((hue + 120) * MathF.PI / 180)), 128 + (int)(120 * MathF.Sin((hue + 240) * MathF.PI / 180))),
            ['w'] = Pal.Rgb(255, 246, 200),
        };
        foreach (var cr in race.Crates)
            if (cr.Off == 0) Add(cr.X, cr.Y, Art.Crate, cratePal, 1.8f, .3f + .2f * MathF.Sin(frame / 9f), glows: true);
        foreach (var s in race.Slicks) Add(s.X, s.Y, Art.SlickArt, SlickPal, 2.4f, 0);
        foreach (var s in race.Shots) Add(s.X, s.Y, Art.ShotArt, ShotPal, 1.1f, .5f, glows: true);
        foreach (var w in race.Wasps) Add(w.X, w.Y, Art.WaspArt, WaspPal, 1.2f, 1.2f + .3f * MathF.Sin(frame * .6f), glows: true);
        foreach (var r in race.Rocks)
        {
            if (r.Warn > 0)
            {
                Add(r.X, r.Y, Art.Shade, ShadePal, 1.2f + (90 - r.Warn) / 50f, 0);
                Add(r.X, r.Y, Art.Falling, RockPal, 2.2f, r.Warn * .12f);
            }
            else Add(r.X, r.Y, Art.RockArt, RockPal, 2.6f, 0);
        }

        if (race.Kind == RaceKind.TimeTrial && me.Lap >= 1 && !me.Finished && race.GhostAt(race.Tick - me.LapStart) is { } g)
            AddKart(g.X, g.Y, g.Ang, 0, 0, null, me.Driver.Body, true);
        foreach (var o in race.Karts)
            if (!o.Out) AddKart(o.X, o.Y, o.Ang + o.SpinVis + o.Slip, o.Hop, 0, o, o.Driver.Body, false);
        Sprites.Sort((p, q) => q.Dep.CompareTo(p.Dep));

        void AddKart(float x, float y, float ang, int hop, int _, Kart? kart, int body, bool ghost)
        {
            var va = MathF.Atan2(y - cy, x - cx);
            var d = Track.Wrap(ang - va);
            var ad = Math.Abs(d);
            var art = ad < .5f ? Art.Back : ad < 2.6f ? Art.Side : Art.Front;
            Add(x, y, art, KartPal(body), 3, MathF.Sin(Math.Min(1, hop / 9f) * MathF.PI) * .5f, art == Art.Side && d < 0, kart, false, ghost);
        }
    }

    private static void DrawSprite(Canvas c, ViewSpec v, Sprite o, Race race, int frame, bool dark, float ambient)
    {
        if (o.Ghost && frame % 3 == 0) return;
        var light = 1f;
        if (dark && !o.Glows)
        {
            var inCone = Math.Abs(o.Lat) < 2 + o.Dep * .38f && o.Dep < 70;
            light = Math.Max(o.Kart != null ? .55f : ambient, inCone ? Math.Clamp(1.05f - o.Dep / 70f, 0, 1) : 0);
        }
        if (o.Ghost) light *= .5f;
        var (x0, y0, ww, hh) = Blit(c, v, o, light);
        var k = o.Kart;
        if (k == null) return;
        var by = y0 + hh - 1;
        if (k.Drift != 0)
        {
            var cl = SparkColors[k.DriftLevel];
            for (var i = 0; i < 1 + k.DriftLevel; i++)
            {
                c.Set(x0 - 1 - Jitter.Next(2), by - Jitter.Next(3), cl);
                c.Set(x0 + ww + Jitter.Next(2), by - Jitter.Next(3), cl);
            }
        }
        if (k.Boost > 0)
        {
            var m = x0 + ww / 2;
            c.Set(m - 1, by + 1, Pal.Rgb(255, 200, 40));
            c.Set(m, by + 1, Pal.Rgb(255, 120, 30));
            c.Set(m, by + 2, Jitter.Next(2) == 0 ? Pal.Rgb(255, 60, 20) : Pal.Rgb(255, 220, 90));
        }
        if (k.Draft > 30 && frame % 4 < 2)
        {
            c.Set(x0 - 2, y0 + hh / 2, Pal.Rgb(200, 220, 255));
            c.Set(x0 + ww + 1, y0 + hh / 2, Pal.Rgb(200, 220, 255));
        }
        if (k.Shield > 0 && (k.Shield > 90 || frame % 6 < 3))
        {
            int cxp = x0 + ww / 2, cyp = y0 + hh / 2, rad = Math.Max(3, ww / 2 + 1);
            for (var i = 0; i < 16; i++)
            {
                var an = i * MathF.PI / 8 + frame * .1f;
                if (i % 2 == 0) c.Set(cxp + (int)MathF.Round(MathF.Cos(an) * rad), cyp + (int)MathF.Round(MathF.Sin(an) * rad * .7f), Pal.Rgb(60, 220, 255));
            }
        }
        if (k.Magnet > 0 && frame % 4 < 2) c.Set(x0 + ww / 2, y0 - 2, Pal.Rgb(255, 60, 60));
        if (race.Kind == RaceKind.Battle)
            for (var i = 0; i < 3; i++)
                c.Set(x0 + ww / 2 - 2 + i * 2, y0 - 2, i < k.Lanterns ? Pal.Rgb(255, 170, 40) : Pal.Rgb(60, 40, 30));
        if (k.Invuln > 0 && k.Spin == 0 && frame % 4 == 0 && race.Kind == RaceKind.Battle) c.Set(x0 + ww / 2, y0 - 1, Pal.White);
    }

    private static (int X0, int Y0, int W, int H) Blit(Canvas c, ViewSpec v, Sprite o, float light)
    {
        var art = o.Art;
        int ww = Math.Max(1, (int)MathF.Round(art.W * o.Px)), hh = Math.Max(1, (int)MathF.Round(art.H * o.Px));
        int x0 = (int)MathF.Round(o.Sx - ww / 2f), y0 = (int)MathF.Round(o.Sy - hh);
        for (var yy = 0; yy < hh; yy++)
        {
            var y = y0 + yy;
            if (y < 0 || y >= v.Height) continue;
            var ay = Math.Min(art.H - 1, yy * art.H / hh);
            var row = art.Rows[ay];
            for (var xx = 0; xx < ww; xx++)
            {
                var x = x0 + xx;
                if ((uint)x > 63) continue;
                var ax = Math.Min(art.W - 1, xx * art.W / ww);
                if (o.Flip) ax = art.W - 1 - ax;
                var ch = row[ax];
                if (ch == '.' || !o.Pal.TryGetValue(ch, out var col)) continue;
                c.Px[y * 64 + x] = light < 1 ? Pal.Scale(col, light) : col;
            }
        }
        return (x0, y0, ww, hh);
    }
}
