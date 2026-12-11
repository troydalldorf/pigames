using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Lanternfall.Bits;

namespace Lanternfall;

// Effects and drawing. The room is 64x56 pixels under an 8-row strip of lives, oil, flares, keys and gems.
// Everything in the room is dimmed by a light map: the lantern, flares, embers, gems and the Heartstone
// light their surroundings; a lit room is bright all over.
public partial class LanternfallGame
{
    private static Color Color2(int rgb) => Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

    private static readonly Color Bone = Color2(0xefe3cf), Lamp = Color2(0xffb347), LampHot = Color2(0xfff2a8), Flame = Color2(0xff7a2f);
    private static readonly Color Gold = Color2(0xffd23f), Crystal = Color2(0x5ff5e0), CrystalDark = Color2(0x2fb5a8), Heart = Color2(0xff4f8b);
    private static readonly Color FlareRed = Color2(0xff5a3c), Helmet = Color2(0xf2c14e), Skin = Color2(0xf1c27d), Suit = Color2(0x3e7cf0);
    private static readonly Color Seat2 = Color2(0x3ddc97), Legs = Color2(0x2a4aa0), Legs2 = Color2(0x1f8a5c), Boots = Color2(0x5d4037);
    private static readonly Color Eye = Color2(0x1a1a1a), Rung = Color2(0xc48a4a), Rail = Color2(0x8a5a2b), Rope = Color2(0xb99668);
    private static readonly Color BeltTop = Color2(0xe0e4e8), BeltDark = Color2(0x5d6470), BeltBody = Color2(0x3b3f47), Bolt = Color2(0x9aa0a8);
    private static readonly Color Sand = Color2(0xb08850), SandHot = Color2(0xd8b070), Crack = Color2(0x4a3520), SpikeTip = Color2(0xf0f4ff);
    private static readonly Color SpikeSide = Color2(0xa0a8b8), SpikeBase = Color2(0x6a7080), Bowl = Color2(0x8d6e63), Stand = Color2(0x5d4037);
    private static readonly Color Ash = Color2(0x6a2a10), Oil1 = Color2(0x81c784), Oil2 = Color2(0x4caf50), Spout = Color2(0x8d8d8d);
    private static readonly Color Shell = Color2(0x4b2f6e), ShellLight = Color2(0x6a3f99), ShellStun = Color2(0x6d5a8a), ShellStunLight = Color2(0x8a78a8);
    private static readonly Color BeetleLeg = Color2(0x2a1d3a), BeetleEye = Color2(0xff3b30), Ember = Color2(0xc0392b);
    private static readonly Color HudDim = Color2(0x2a2236), Dust1 = Color2(0xcfc3b0);
    private const float Unlit = 0.14f, LitAll = 0.92f;

    private static readonly Color Steel = Color2(0xc8d0dc), SteelDark = Color2(0x6a7480), Haft = Color2(0xa0703c), Cable = Color2(0x5a6068);
    private static readonly Color Rust = Color2(0x9a5a34), RustLight = Color2(0xc8804a), Cage = Color2(0xd0a040);
    private static readonly Color Lava = Color2(0xff5a14), LavaHot = Color2(0xffd040), LavaDark = Color2(0xa01c08), Gas = Color2(0x5a7a30);
    private static readonly Color Grate = Color2(0x6a6a72), Steam = Color2(0xe8eef4), Boulder = Color2(0x8a7a6a), BoulderDark = Color2(0x4a4038);
    private static readonly Color Water = Color2(0x1e5a96), WaterTop = Color2(0x7fd0ff), Foam = Color2(0xdff4ff), Cork = Color2(0xc89a5a);
    private static readonly Color EelBody = Color2(0x3f8f6a), EelBelly = Color2(0x9ad8a0), EelEye = Color2(0xffe14a), LeverPost = Color2(0x707a88), LeverKnob = Color2(0xff4a3c);

    private static Color KeyColor(char k) => k switch { 'r' => Color2(0xff5a4f), 'b' => Color2(0x5a8dff), _ => Color2(0xffe14a) };
    private static Color DoorColor(char d) => d switch { 'R' => Color2(0xe8453c), 'B' => Color2(0x3c7be8), _ => Color2(0xd8b830) };

    private readonly Motes glow = new(0.04f), debris = new(0.1f);
    private readonly FloatingText pops = new();
    private readonly List<Ring> rings = new();
    private readonly float[] light = new float[64 * 64];
    private readonly Random fx = new();
    private string bannerText = "";
    private Color bannerColor = Color.White;
    private int bannerLeft, hitStop, shake, flash, litFade = 99, doorOpening = 99, leverPulled = 99;
    private Color flashColor = Color.White;

    // ---------- Effects ----------

    private void UpdateEffects()
    {
        glow.Update();
        debris.Update();
        pops.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        if (shake > 0) shake--;
        if (flash > 0) flash--;
        if (bannerLeft > 0) bannerLeft--;
        if (litFade < 99) litFade++;
        if (leverPulled < 99) leverPulled++;
        if (doorOpening < 99)
        {
            doorOpening++;
            // The opened door's bars drop out one block at a time, from the top.
            foreach (var (tx, ty, k) in DoorTiles())
                if (doorOpening == k * 5 + 1)
                    for (var i = 0; i < 8; i++)
                        debris.Add(tx * T + Rand(0, 4), ty * T + Rand(0, 4), Rand(-0.4f, 0.4f), Rand(0, 0.6f), DoorColor(room[tx, ty]), 30 + (int)Rand(0, 20));
        }
    }

    /// <summary>The blocks of the room's opened doors, numbered from the top of each door.</summary>
    private IEnumerable<(int Tx, int Ty, int K)> DoorTiles()
    {
        for (var tx = 0; tx < Mine.Cols; tx++)
        for (var ty = 0; ty < Mine.Rows; ty++)
        {
            var c = room[tx, ty];
            if (c is not ('R' or 'B' or 'Y') || !opened.Contains(room.Key + c)) continue;
            var k = 0;
            while (room[tx, ty - k - 1] == c) k++;
            yield return (tx, ty, k);
        }
    }

    private void Shake(int ticks) => shake = Math.Max(shake, ticks);

    private void Flash(Color color, int ticks)
    {
        flash = Math.Max(flash, ticks);
        flashColor = color;
    }

    private void AddRing(float x, float y, Color color, Color alt, float max, float speed) =>
        rings.Add(new Ring(x, y + Mine.Top, speed, max) { Color = color, AltColor = alt });

    private void BannerShow(string text, Color color, int life)
    {
        bannerText = text;
        bannerColor = color;
        bannerLeft = life;
    }

    private void Pop(string text, float x, float y, Color color) => pops.Add(text, x, y + Mine.Top, color, 50);

    private void Burst(float x, float y, int n, Color color, float speed)
    {
        for (var i = 0; i < n; i++) glow.Add(x, y, Rand(-0.5f, 0.5f) * speed, Rand(-0.5f, 0.5f) * speed - 0.3f, color, 16 + (int)Rand(0, 16));
    }

    private void Dust(Caver c, int n)
    {
        for (var i = 0; i < n; i++) debris.Add(c.X + 1.5f + Rand(-1.5f, 1.5f), c.Y + H - 0.5f, Rand(-0.6f, 0.6f), Rand(-0.5f, -0.1f), Dust1, 10, 0.05f);
    }

    private float Rand(float min, float max) => min + (float)fx.NextDouble() * (max - min);
    private static int Hash(int a, int b)
    {
        var h = a * 374761393 + b * 668265263;
        h = (h ^ (h >> 13)) * 1274126177;
        return (h ^ (h >> 16)) & 0x7fffffff;
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay screen)
    {
        if (choosing)
        {
            DrawPicker(screen);
            return;
        }
        // Player 2 sits across the table: on their turn the whole picture turns round to face them.
        IDisplay display = Relay && active == 1 ? new RotatedDisplay(screen) : screen;
        var amplitude = shake > 6 ? 2 : 1;
        var ox = shake > 0 ? fx.Next(-amplitude, amplitude + 1) : 0;
        var oy = shake > 0 ? fx.Next(-1, 2) : 0;
        var tint = flash > 0 ? flash * 0.08f : 0;
        BuildLight();
        var dim = new FxView(display) { OffsetX = ox, OffsetY = oy, Light = light, Tint = flashColor, TintAmount = tint, MinY = Mine.Top };
        var bright = new FxView(display) { OffsetX = ox, OffsetY = oy, Tint = flashColor, TintAmount = tint, MinY = Mine.Top };

        DrawTiles(dim, bright);
        DrawItems(dim, bright);
        DrawCreatures(dim, bright);
        DrawBuckets(dim);
        DrawSteam(bright);
        foreach (var f in room.Flares)
        {
            Put(bright, f.X, f.Y, tick % 8 < 4 ? Color.White : FlareRed);
            Put(bright, f.X, f.Y - 1, FlareRed);
        }
        var c = cavers[active];
        if (!c.Down && !(ended && Won) && !(c.Safe > 0 && tick % 8 < 3)) DrawCaver(dim, bright, c);
        if ((lift > 0 || arrive > 0) && !ended) DrawCageFront(dim, c);
        debris.Draw(dim, Mine.Top);
        glow.Draw(bright, Mine.Top);
        foreach (var r in rings) r.Draw(bright);
        pops.Draw(bright);
        DrawHud(display);
        DrawBanners(display);
        if (MapOpen) DrawMap(display);
    }

    private void BuildLight()
    {
        var lights = new List<(float X, float Y, float R, float I)>();
        var c = cavers[active];
        if (!c.Down && !ended && !(c.Breath > 0 && c.Y + 1 > waterY + 8))
            lights.Add((c.X + 1.5f + c.Face * 0.8f, c.Y + 1, (c.Oil > 0 ? 15 : 6) + (c.Blaze > 0 ? 24 : 0) + MathF.Sin(tick * 0.15f) * 0.5f + Rand(0, 0.6f), 1));
        foreach (var e in room.Creatures)
            if (e.Kind == 'e' && !e.Out) lights.Add((e.X + 1.5f, e.Y + 1.5f, 7 + Rand(0, 1), 0.9f));
        foreach (var f in room.Flares) lights.Add((f.X, f.Y, (f.Landed ? 15 : 8) + Rand(0, 2), 1));
        // Lava glows; so does a vent while it's blowing.
        for (var tx = 0; tx < Mine.Cols; tx += 2)
        for (var ty = 0; ty < Mine.Rows; ty++)
            if (room[tx, ty] == 'a' || room[tx + 1, ty] == 'a') lights.Add((tx * T + 4, ty * T + 1, 9 + MathF.Sin(tick * 0.05f + tx) * 1.5f, 0.75f));
        foreach (var (vx, vy) in room.Vents)
            if (VentPhase(vx, vy) >= VentOn) lights.Add((vx * T + 2, vy * T - 6, 7, 0.55f));
        foreach (var o in room.Items)
        {
            if (o.Gone) continue;
            if (o.Kind == '*') lights.Add((o.X + 2, o.Y + 2, 11 + MathF.Sin(tick * 0.04f) * 2, 1));
            else if (o.Kind == 'g') lights.Add((o.X + 2, o.Y + 2, 3.5f, 0.7f));
            else if (o.Kind == 'v') lights.Add((o.X + 2, o.Y, 9 + MathF.Sin(tick * 0.06f), 0.8f));
        }
        var ambient = lit.Contains(room.Key) ? Unlit + (LitAll - Unlit) * Math.Min(1, litFade / 30f) : Unlit;
        if (ended && Won) ambient = 0.6f;
        for (var y = 0; y < Mine.Height; y++)
        for (var x = 0; x < Mine.Width; x++)
        {
            var l = ambient;
            foreach (var (lx, ly, r, i) in lights)
            {
                var dx = x - lx;
                var dy = y - ly;
                var d2 = dx * dx + dy * dy;
                if (d2 >= r * r) continue;
                var f = i * Math.Min(1, (1 - MathF.Sqrt(d2) / r) * 1.6f);
                if (f > l) l = f;
            }
            light[(y + Mine.Top) * 64 + x] = l;
        }
    }

    private static void Put(IDisplay d, float x, float y, Color c) =>
        d.SetPixel((int)MathF.Round(x), (int)MathF.Round(y) + Mine.Top, c);

    private void DrawTiles(IDisplay dim, IDisplay bright)
    {
        var roomLit = lit.Contains(room.Key);
        for (var ty = 0; ty < Mine.Rows; ty++)
        for (var tx = 0; tx < Mine.Cols; tx++)
        {
            var c = room[tx, ty];
            for (var ly = 0; ly < T; ly++)
            for (var lx = 0; lx < T; lx++)
            {
                var p = TilePixel(c, tx, ty, lx, ly, roomLit);
                var x = tx * T + lx;
                var y = ty * T + ly + Mine.Top;
                if (WaterPixel(tx * T + lx, ty * T + ly, p != null && Solid(tx, ty)) is { } wet)
                {
                    // Under the water: ladders, ropes and the rest show through it, washed blue.
                    (wet.Bright ? bright : dim).SetPixel(x, y, p is { } under && !wet.Bright ? FxView.Mix(under, wet.Color, 0.5f) : wet.Color);
                    continue;
                }
                if (p is { } color)
                {
                    var glowing = (c == 'L' && roomLit && ly < 2) || (c == 'l' && color == LeverKnob) || c == 'a';
                    (glowing ? bright : dim).SetPixel(x, y, color);
                }
                else dim.SetPixel(x, y, BackPixel(tx, ty, lx, ly));
            }
        }
    }

    private Color BackPixel(int tx, int ty, int lx, int ly)
    {
        var back = room.Def.Back;
        return (ly == 0 && (tx + ty) % 3 == 0) || (lx == 0 && ly < 2 && Hash(tx, ty) % 4 == 0) ? FxView.Scale(back, 0.6f) : back;
    }

    private Color? TilePixel(char c, int tx, int ty, int lx, int ly, bool roomLit)
    {
        var d = room.Def;
        switch (c)
        {
            case '#':
                if (room[tx, ty - 1] != '#' && ly == 0) return d.High;
                var off = (ty & 1) == 1 ? 0 : 2;
                if (ly == 0 || lx == off) return d.Dark;
                return Hash(tx * 4 + lx, ty * 4 + ly) % 7 == 0 ? FxView.Scale(d.High, 0.8f) : d.Stone;
            case '%':
                // Cracked rock: the same stone, split by pale cracks that catch the lantern light.
                if (room[tx, ty - 1] is not ('#' or '%') && ly == 0) return d.High;
                if ((lx + ly) == 2 + (Hash(tx, ty) & 1) || (lx == 3 && ly == 1) || (lx == 0 && ly == 3)) return d.High;
                if (lx == ly) return d.Dark;
                return d.Stone;
            case '=':
                return ly == 1 ? Cable : null;
            case 'a':
            {
                // Lava: a crust that churns, bright where it breaks.
                var heat = MathF.Sin(tx * 2.1f + lx * 1.3f + tick * 0.07f) + MathF.Sin(ly * 1.7f - tick * 0.05f + tx);
                if (ly == 0) return heat > 0.8f ? LavaHot : Lava;
                return heat > 1.1f ? LavaHot : heat > -0.6f ? Lava : LavaDark;
            }
            case 'w':
                // A vent grate: bars over a dark slot, glowing red as it gets ready to blow.
                if (ly == 0) return lx % 2 == 0 ? Grate : VentPhase(tx, ty) >= VentWarn ? Flame : Color2(0x1a1a1e);
                return ly == 3 || lx is 0 or 3 ? Grate : FxView.Scale(Grate, 0.5f);
            case '&':
                // Rubble: round boulders, too big for the pick.
                var b = Hash(tx * 4 + lx / 2, ty * 4 + ly / 2) % 5;
                if ((lx + ly) % 3 == 0 && b < 2) return BoulderDark;
                return b == 0 ? FxView.Scale(Boulder, 1.2f) : Boulder;
            case 'x':
                // Firedamp: a faint, drifting green haze.
                return Hash(tx * 4 + lx + (tick >> 4), ty * 4 + ly) % 5 == 0 ? Gas : null;
            case 'l':
                return LeverPixel(tx, ty, lx, ly);
            case '~':
                if (room.Crumbled.Contains((tx, ty))) return null;
                var shaking = room.Crumbling.GetValueOrDefault((tx, ty)) > 0 && tick % 8 < 4;
                if ((lx + ly * 3 + tx) % 5 == 0) return Crack;
                return shaking ? SandHot : Sand;
            case '>' or '<':
                if (ly == 0)
                {
                    var phase = ((lx + tx * 4 + (c == '>' ? -1 : 1) * (tick >> 3)) % 4 + 4) % 4;
                    return phase < 2 ? BeltTop : BeltDark;
                }
                return lx == 1 && ly == 2 ? Bolt : BeltBody;
            case 'H':
                if (lx == 0 || lx == 3) return Rail;
                return ly == 1 || ly == 3 ? Rung : null;
            case '|':
                return lx == 1 + (((ly + ty * 4) >> 1) & 1) ? Rope : null;
            case '^':
                if (ly == 3) return SpikeBase;
                if (lx == 1 || lx == 3) return ly == 1 ? SpikeTip : ly > 1 ? SpikeSide : null;
                return ly == 2 && lx == 2 ? SpikeSide : null;
            case 'R' or 'B' or 'Y':
                if (opened.Contains(room.Key + c))
                {
                    // Bars still falling away after the door opened.
                    var k = 0;
                    while (room[tx, ty - k - 1] == c) k++;
                    if (doorOpening > k * 5) return null;
                }
                var col = DoorColor(c);
                if (lx == 0 || lx == 3) return FxView.Scale(col, 0.5f);
                var keyhole = ly == 2 && lx == 1 && room[tx, ty - 1] == c && room[tx, ty + 1] != c;
                return keyhole ? Color2(0x111111) : col;
            case 'L':
                if (ly == 2) return Bowl;
                if (ly == 3) return lx is 1 or 2 ? Stand : null;
                if (roomLit)
                {
                    var f = (tick >> 3) + lx;
                    if (lx is 1 or 2) return ly == 1 ? (f % 3 != 0 ? Flame : Gold) : (f % 2 != 0 ? Gold : null);
                    return ly == 1 && f % 4 == 0 ? Flame : null;
                }
                return ly == 1 && lx == 2 && tick % 80 < 40 ? Ash : null;
            default:
                return null;
        }
    }

    private void DrawItems(IDisplay dim, IDisplay bright)
    {
        foreach (var o in room.Items)
        {
            if (o.Gone) continue;
            var x = o.X;
            var y = o.Y + (int)MathF.Round(MathF.Sin(tick * 0.05f + o.X) * 0.6f);
            switch (o.Kind)
            {
                case 'g':
                    var twinkle = (tick >> 4) % 3 == 0;
                    Put(bright, x + 1, y + 1, Crystal);
                    Put(bright, x + 2, y + 1, twinkle ? Color.White : CrystalDark);
                    Put(bright, x + 1, y + 2, CrystalDark);
                    Put(bright, x + 2, y + 2, Crystal);
                    Put(dim, x + 1, y, CrystalDark);
                    Put(dim, x + 2, y + 3, CrystalDark);
                    break;
                case 'o':
                    for (var i = 0; i < 3; i++)
                    for (var j = 1; j < 4; j++)
                        Put(dim, x + i, y + j, j == 1 ? Oil1 : Oil2);
                    Put(dim, x + 2, y, Spout);
                    Put(dim, x + 1, y + 2, Gold);
                    break;
                case 'p':
                    foreach (var (i, j) in new[] { (0, 1), (1, 0), (2, 0), (3, 1) }) Put(dim, x + i, y + j, i is 1 or 2 ? Steel : SteelDark);
                    foreach (var (i, j) in new[] { (2, 1), (1, 2), (0, 3) }) Put(dim, x + i, y + j, Haft);
                    if ((tick >> 4) % 4 == 1) Put(bright, x + 2, y, Color.White);
                    break;
                case 'v':
                    DrawCage(dim, bright, o.X, o.Y + 3);
                    break;
                case 'j':
                    // The grapple: a hook and a coil of rope.
                    foreach (var (i, j) in new[] { (2, 0), (3, 0), (3, 1), (1, 0) }) Put(dim, x + i, y + j, Steel);
                    foreach (var (i, j) in new[] { (2, 1), (1, 2), (2, 2), (0, 3), (1, 3), (2, 3), (3, 3) }) Put(dim, x + i, y + j, Rope);
                    if ((tick >> 4) % 4 == 3) Put(bright, x + 3, y, Color.White);
                    break;
                case 'n':
                    for (var i = 0; i < 3; i++)
                    {
                        Put(bright, x + i, y + 1, Color.White);
                        Put(dim, x + i, y + 2, FlareRed);
                        Put(dim, x + i, y + 3, FlareRed);
                    }
                    break;
                case 'k':
                    foreach (var (i, j) in new[] { (0, 0), (0, 1), (0, 2), (1, 2), (2, 2), (2, 0), (2, 1), (3, 2) }) Put(dim, x + i, y + j + 1, i < 2 && j < 2 ? Cork : Boots);
                    Put(dim, x, y + 3, Cork);
                    Put(dim, x + 3, y + 3, Cork);
                    if ((tick >> 4) % 4 == 2) Put(bright, x, y + 1, Color.White);
                    break;
                case 'r' or 'b' or 'y':
                    var kc = KeyColor(o.Kind);
                    foreach (var (i, j) in new[] { (0, 1), (1, 1), (0, 2), (1, 2), (2, 1), (3, 1), (3, 2) }) Put(dim, x + i, y + j, kc);
                    if ((tick >> 4) % 4 == 0) Put(bright, x, y + 1, Color.White);
                    break;
                case '*':
                    var p = (tick >> 5) % 2;
                    for (var j = 0; j < 4; j++)
                    for (var i = 0; i < 3; i++)
                        if (!((j == 0 || j == 3) && i != 1))
                            Put(bright, x + i, y + j, (i + j + p) % 3 == 0 ? Color.White : Heart);
                    break;
            }
        }
    }

    private void DrawCreatures(IDisplay dim, IDisplay bright)
    {
        foreach (var e in room.Creatures)
        {
            if (e.Kind == 'f')
            {
                if (e.Out) continue;
                // An eel: a green ribbon that wriggles, with a yellow eye that shows in the dark.
                var head = e.Dir > 0 ? 3 : 0;
                for (var i = 0; i < 4; i++)
                {
                    var wy = e.Leaping ? (i == head ? 0 : 1) : ((i + (tick >> 3)) % 2);
                    Put(dim, e.X + i, e.Y + wy, i == head ? EelBody : EelBelly);
                    Put(dim, e.X + i, e.Y + wy + 1, EelBody);
                }
                Put(bright, e.X + head, e.Y + (e.Leaping ? 0 : (head + (tick >> 3)) % 2), EelEye);
                continue;
            }
            if (e.Out && e.Kind == 'e') continue;
            if (e.Kind == 'c')
            {
                var stunned = e.Stun > 0 || e.Out;
                for (var i = 0; i < 4; i++)
                {
                    Put(dim, e.X + i, e.Y, stunned ? ShellStun : Shell);
                    Put(dim, e.X + i, e.Y + 1, stunned ? ShellStunLight : ShellLight);
                }
                var step = (tick >> 4) % 2;
                Put(dim, e.X + step, e.Y + 2, BeetleLeg);
                Put(dim, e.X + 2 + step, e.Y + 2, BeetleLeg);
                // Its eye glows in the dark: the one thing you see of a beetle beyond the lantern.
                if (!stunned) Put(bright, e.X + (e.Dir > 0 ? 3 : 0), e.Y, BeetleEye);
                else if (tick % 40 < 20) Put(bright, e.X + 1, e.Y - 2, Gold);
            }
            else
            {
                var hot = tick % 12 < 6;
                Put(bright, e.X + 1, e.Y, Gold);
                Put(bright, e.X, e.Y + 1, Flame);
                Put(bright, e.X + 1, e.Y + 1, hot ? Color.White : Gold);
                Put(bright, e.X + 2, e.Y + 1, Flame);
                Put(bright, e.X + 1, e.Y + 2, Ember);
            }
        }
    }

    /// <summary>Steam vents: a few wisps while they hiss, then a roaring white column three blocks high.</summary>
    private void DrawSteam(IDisplay bright)
    {
        foreach (var (vx, vy) in room.Vents)
        {
            var phase = VentPhase(vx, vy);
            if (phase < VentWarn) continue;
            if (phase < VentOn)
            {
                if (tick % 6 == 0) glow.Add(vx * T + Rand(0.5f, 3.5f), vy * T - 1, Rand(-0.1f, 0.1f), Rand(-0.5f, -0.2f), Steam, 12);
                continue;
            }
            for (var y = 1; y <= 12; y++)
            for (var x = 0; x < T; x++)
                if (Hash(x + vx * 4, y + tick / 2) % 3 != 0 || y < 4)
                    Put(bright, vx * T + x, vy * T - y, Hash(x, y + tick) % 4 == 0 ? Color.White : FxView.Scale(Steam, 0.6f + 0.4f * (12 - y) / 12f));
        }
    }

    /// <summary>The lift cage, its floor at <paramref name="floorY"/>: a gold frame two blocks tall on a cable from the roof.</summary>
    private void DrawCage(IDisplay dim, IDisplay bright, float x, float floorY)
    {
        for (var y = 0f; y < floorY - 7; y++) Put(dim, x + 2, y, Cable);
        for (var j = 0; j <= 7; j++)
        {
            Put(dim, x, floorY - j, Cage);
            Put(dim, x + 4, floorY - j, Cage);
        }
        for (var i = 1; i < 4; i++)
        {
            Put(dim, x + i, floorY, Cage);
            Put(dim, x + i, floorY - 7, Cage);
        }
        if (tick % 30 < 15) Put(bright, x + 2, floorY - 8, Gold);
    }

    /// <summary>While the lift goes down: the cage drawn round the caver, sinking with them.</summary>
    private void DrawCageFront(IDisplay dim, Caver c)
    {
        var floorY = c.Y + H;
        for (var j = 0; j <= 7; j++)
        {
            Put(dim, c.X - 0.5f, floorY - j, Cage);
            Put(dim, c.X + 3.5f, floorY - j, Cage);
        }
        for (var i = 0; i < 3; i++) Put(dim, c.X + i + 0.5f, floorY, Cage);
        for (var y = 0f; y < floorY - 7; y++) Put(dim, c.X + 1.5f, y, Cable);
    }

    /// <summary>A sluice lever standing on the floor, or a pull chain hung from the roof: its handle is up
    /// while the sluices are shut and down while they're open.</summary>
    private Color? LeverPixel(int tx, int ty, int lx, int ly)
    {
        var open = flooded.Contains(depth);
        var swing = leverPulled < 12;
        if (Solid(tx, ty + 1))
        {
            // Floor lever: a base plate, and a handle leaning left (shut) or right (open), its red knob lit.
            if (ly == 3) return LeverPost;
            var lean = swing ? 0 : open ? 1 : -1;
            var (kx, mx, bx) = lean switch { -1 => (0, 0, 1), 1 => (3, 3, 2), _ => (1, 1, 1) };
            if (ly == 0) return lx == kx ? LeverKnob : null;
            if (ly == 1) return lx == mx ? Rail : null;
            return lx == bx ? Rail : lx is 1 or 2 ? LeverPost : null;
        }
        // Pull chain: links from the roof, a red handle at the bottom; it hangs lower once pulled.
        var drop = open ? 1 : 0;
        if (lx != 1) return ly == 3 - (1 - drop) && lx is 0 or 2 ? LeverKnob : null;
        if (ly < 3 - (1 - drop)) return (ly + ty) % 2 == 0 ? LeverPost : Bolt;
        return ly == 3 - (1 - drop) ? LeverKnob : null;
    }

    /// <summary>Water at a room pixel: washed blue below the surface, deeper further down, with a bright
    /// rippling surface line and bubbles drifting up. Null above the water, and in solid rock.</summary>
    private (Color Color, bool Bright)? WaterPixel(int x, int y, bool rock)
    {
        if (rock || y < waterY) return null;
        var top = (int)MathF.Ceiling(waterY);
        if (y == top)
        {
            var ripple = MathF.Sin((x + tick * 0.15f) * 0.7f) > 0.6f;
            return (ripple ? Foam : WaterTop, ripple && (x + tick / 4) % 9 == 0);
        }
        if (Hash(x, y + tick / 6) % 97 == 0) return (WaterTop, false);
        var deep = Math.Min(1, (y - waterY) / 20f);
        return (FxView.Scale(Water, 0.9f - deep * 0.45f), false);
    }

    private void DrawBuckets(IDisplay dim)
    {
        foreach (var k in room.Buckets)
        {
            // Trolley wheels on the cable, two hangers, and the bucket: a rim you can stand on and a rusty body.
            Put(dim, k.X + 1, k.CableY - 1, SteelDark);
            Put(dim, k.X + 4, k.CableY - 1, SteelDark);
            for (var y = k.CableY; y < k.Y; y++)
            {
                Put(dim, k.X, y, Cable);
                Put(dim, k.X + Bucket.Wide - 1, y, Cable);
            }
            for (var i = 0; i < Bucket.Wide; i++) Put(dim, k.X + i, k.Y, RustLight);
            for (var i = 0; i < Bucket.Wide; i++) Put(dim, k.X + i, k.Y + 1, i is 0 or Bucket.Wide - 1 ? RustLight : Rust);
            for (var i = 1; i < Bucket.Wide - 1; i++) Put(dim, k.X + i, k.Y + 2, Rust);
        }
    }

    private void DrawCaver(IDisplay dim, IDisplay bright, Caver c)
    {
        var suit = c.Id == 0 ? Suit : Seat2;
        var legs = c.Id == 0 ? Legs : Legs2;
        var a = (c.Walk >> 4) & 1;
        Color?[][] rows;
        if (c.Climbing)
            rows = new[]
            {
                new Color?[] { Helmet, LampHot, Helmet }, new Color?[] { Helmet, Helmet, Helmet },
                new Color?[] { a == 1 ? Skin : suit, suit, a == 1 ? suit : Skin }, new Color?[] { suit, suit, suit },
                new Color?[] { legs, null, legs }, new Color?[] { a == 1 ? Boots : null, null, a == 1 ? null : Boots },
            };
        else
        {
            rows = new[]
            {
                new Color?[] { Helmet, Helmet, LampHot }, new Color?[] { Skin, Skin, Eye }, new Color?[] { suit, suit, suit },
                new Color?[] { suit, Skin, suit }, new Color?[] { legs, null, legs },
                a == 1 ? new Color?[] { Boots, null, null } : new Color?[] { null, null, Boots },
            };
            if (c.Walk == 0 || !c.Grounded) rows[5] = new Color?[] { Boots, null, Boots };
        }
        for (var r = 0; r < H; r++)
        for (var k = 0; k < W; k++)
        {
            var color = rows[r][c.Face > 0 || c.Climbing ? k : 2 - k];
            if (color is not { } col) continue;
            Put(col == LampHot ? bright : dim, c.X + k, c.Y + r, col);
        }
    }

    private void DrawHud(IDisplay d)
    {
        for (var y = 0; y < Mine.Top; y++)
        for (var x = 0; x < 64; x++)
            d.SetPixel(x, y, Color.Black);
        var c = cavers[active];
        var suit = c.Id == 0 ? Suit : Seat2;
        for (var i = 0; i < Caver.StartLives; i++)
        {
            var on = i < c.Lives;
            d.SetPixel(1 + i * 3, 2, on ? Helmet : Color2(0x3a2f1a));
            d.SetPixel(2 + i * 3, 2, on ? LampHot : Color2(0x3a2f1a));
            d.SetPixel(1 + i * 3, 3, on ? suit : Color2(0x1c2840));
            d.SetPixel(2 + i * 3, 3, on ? suit : Color2(0x1c2840));
        }
        d.SetPixel(18, 2, LampHot);
        d.SetPixel(18, 3, Flame);
        var width = (int)MathF.Ceiling(c.Oil / (float)Caver.FullOil * 11);
        var oilColor = c.Oil > 30 ? Color2(0xff9a3c) : tick % 40 < 20 ? Color2(0xff3b30) : Color2(0x7a1a10);
        for (var i = 0; i < 11; i++)
        {
            d.SetPixel(20 + i, 2, i < width ? oilColor : Color2(0x2a1d14));
            d.SetPixel(20 + i, 3, i < width ? FxView.Scale(oilColor, 0.7f) : Color2(0x2a1d14));
        }
        for (var i = 0; i < Caver.StartFlares; i++)
        {
            var on = i < c.Flares;
            d.SetPixel(32 + i * 2, 1, on ? Color.White : Color2(0x2a1414));
            for (var j = 2; j < 5; j++) d.SetPixel(32 + i * 2, j, on ? Color2(0xff3b30) : Color2(0x2a1414));
        }
        var n = 0;
        foreach (var k in new[] { 'r', 'b', 'y' })
        {
            var on = keys[k] > 0;
            for (var j = 0; j < 2; j++)
            for (var m = 0; m < 2; m++)
                d.SetPixel(39 + n * 3 + m, 2 + j, on ? KeyColor(k) : Color2(0x1e1a26));
            n++;
        }
        // The pick and the cork boots, once found.
        var pick = hasPick ? Steel : Color2(0x1e1a26);
        d.SetPixel(48, 2, pick);
        d.SetPixel(49, 1, pick);
        d.SetPixel(50, 2, pick);
        d.SetPixel(49, 2, hasPick ? Haft : pick);
        d.SetPixel(49, 3, hasPick ? Haft : pick);
        d.SetPixel(49, 4, hasPick ? Haft : pick);
        if (depth > 1 || hasBoots)
        {
            var boot = hasBoots ? Cork : Color2(0x1e1a26);
            d.SetPixel(52, 2, boot);
            d.SetPixel(52, 3, boot);
            d.SetPixel(52, 4, hasBoots ? Boots : boot);
            d.SetPixel(53, 4, hasBoots ? Boots : boot);
        }
        if (depth > 2 || hasGrapple)
        {
            var hook = hasGrapple ? Steel : Color2(0x1e1a26);
            d.SetPixel(55, 1, hook);
            d.SetPixel(55, 2, hasGrapple ? Rope : hook);
            d.SetPixel(55, 3, hasGrapple ? Rope : hook);
            d.SetPixel(54, 4, hasGrapple ? Rope : hook);
            d.SetPixel(55, 4, hasGrapple ? Rope : hook);
        }
        TinyFont.Draw(d, Gems < 10 ? 60 : 57, 1, Crystal, Gems.ToString());
        for (var x = 0; x < 64; x += 2) d.SetPixel(x, 6, HudDim);
    }

    /// <summary>Before play, once a deeper depth has been reached: pick where to start.</summary>
    private void DrawPicker(IDisplay d)
    {
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
            d.SetPixel(x, y, Color.Black);
        TinyFont.DrawCentered(d, 32, 3, Lamp, "LANTERNFALL");
        TinyFont.DrawCentered(d, 32, 12, Bone, "START AT");
        for (var i = 1; i <= Mine.Depths.Length; i++)
        {
            var y = 14 + i * 10;
            var open = i <= unlockedDepth;
            var on = i == choice;
            var name = open ? Mine.Depth(i).Name : "? ? ?";
            var color = !open ? Color2(0x3a3440) : on ? (tick % 30 < 20 ? Gold : Lamp) : FxView.Scale(Bone, 0.6f);
            TinyFont.Draw(d, 2, y, color, i.ToString());
            TinyFont.Draw(d, 9, y, color, name);
            if (on) d.SetPixel(0, y + 2, Gold);
        }
        TinyFont.DrawCentered(d, 32, 58, FxView.Scale(Bone, 0.5f), "GREEN GO");
    }

    /// <summary>The mine map: every room seen so far at one pixel a block, with what's still in it.</summary>
    private void DrawMap(IDisplay d)
    {
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
            d.SetPixel(x, y, Color.Black);
        TinyFont.DrawCentered(d, 32, 1, Bone, Mine.Depth(depth).Name);
        int cols = Mine.GridCols(depth), rows = Mine.GridRows(depth);
        var left = (64 - cols * Mine.Cols) / 2;
        const int top = 9;
        foreach (var def in Mine.RoomsOf(depth))
        {
            var ox = left + def.Col * Mine.Cols;
            var oy = top + def.Row * Mine.Rows;
            if (!seen.Contains(def.Key))
            {
                // Unknown: a faint dot in the middle, so the shape of the grid shows.
                d.SetPixel(ox + Mine.Cols / 2, oy + Mine.Rows / 2, Color2(0x181420));
                continue;
            }
            var bright = lit.Contains(def.Key);
            var waterRow = flooded.Contains(def.Depth) ? def.WaterHigh : def.WaterLow;
            for (var ty = 0; ty < Mine.Rows; ty++)
            for (var tx = 0; tx < Mine.Cols; tx++)
                if (MapPixel(def, tx, ty, bright) is { } color) d.SetPixel(ox + tx, oy + ty, color);
                else if (ty >= waterRow) d.SetPixel(ox + tx, oy + ty, FxView.Scale(Water, 0.6f));
        }
        var c = cavers[active];
        if (tick % 30 < 20)
        {
            var px = left + room.Def.Col * Mine.Cols + (int)Math.Clamp((c.X + 1.5f) / T, 0, Mine.Cols - 1);
            var py = top + room.Def.Row * Mine.Rows + (int)Math.Clamp((c.Y + 2) / T, 0, Mine.Rows - 1);
            d.SetPixel(px, py, Color.White);
            d.SetPixel(px, py - 1, Helmet);
        }
        var y0 = top + rows * Mine.Rows + 2;
        var gems = Mine.RoomsOf(depth).Sum(r => r.Map.Select((l, ty) => l.Select((t, tx) => t == 'g' && taken.Contains($"{r.Key}:{tx},{ty}") ? 1 : 0).Sum()).Sum());
        var litHere = $"{LitIn(depth)}/{Mine.RoomsOf(depth).Count()}";
        TinyFont.Draw(d, 1, y0, Crystal, $"{gems}/{Mine.GemsOf(depth)}");
        TinyFont.Draw(d, 63 - TinyFont.Width(litHere), y0, Flame, litHere);
    }

    private Color? MapPixel(RoomDef def, int tx, int ty, bool bright)
    {
        var t = def.Map[ty][tx];
        var id = $"{def.Key}:{tx},{ty}";
        var stone = FxView.Scale(def.Stone, bright ? 0.75f : 0.4f);
        switch (t)
        {
            case '#' or '>' or '<' or '%':
                return t == '%' && broken.Contains(id) ? null : stone;
            case 'H' or '|':
                return FxView.Scale(Rung, bright ? 0.7f : 0.45f);
            case '~':
                return FxView.Scale(Sand, 0.6f);
            case '^':
                return SpikeSide;
            case 'R' or 'B' or 'Y':
                return opened.Contains(def.Key + t) ? null : DoorColor(t);
            case 'l':
                return Color2(0xff5a4f);
            case 'a':
                return Lava;
            case 'w':
                return Grate;
            case 'x':
                return broken.Contains(id) ? null : FxView.Scale(Gas, 0.8f);
            case '&':
                return broken.Contains(id) ? null : FxView.Scale(Boulder, 0.6f);
            case '.' when ropes.Contains(id):
                return FxView.Scale(Rope, 0.7f);
            case 'L':
                return lit.Contains(def.Key) ? Gold : Ash;
            case 'g' or 'r' or 'b' or 'y' or 'o' or 'p' or 'k' or 'j' or 'n':
                if (taken.Contains(id)) return null;
                return t switch { 'g' => Crystal, 'o' => Oil1, 'n' => FlareRed, 'p' or 'k' or 'j' => Color.White, _ => KeyColor(t) };
            case 'v':
                return tick % 20 < 10 ? Gold : Cage;
            default:
                return null;
        }
    }

    private static void Strip(IDisplay d, int y, string text, Color color)
    {
        for (var yy = y - 2; yy < y + 7; yy++)
        for (var x = 0; x < 64; x++)
            if (yy is >= 0 and < 64) d.SetPixel(x, yy, Color.Black);
        TinyFont.DrawCentered(d, 32, y, color, text);
    }

    private void DrawBanners(IDisplay d)
    {
        var c = cavers[active];
        if (bannerLeft > 0 && !ended)
            Strip(d, Mine.Top + 3, bannerText, bannerLeft < 15 && tick % 8 < 4 ? FxView.Scale(bannerColor, 0.55f) : bannerColor);
        if (c.Down && cavers.All(p => p.Lives <= 0) && !ended) Strip(d, 32, "LANTERN OUT", Flame);
        if (!ended) return;
        var blink = tick % 80 < 56;
        if (Relay)
        {
            Strip(d, 14, Won ? Mine.Depth(depth).Name : "LANTERNS OUT", Won ? (tick % 20 < 12 ? Gold : Color.White) : Flame);
            Strip(d, 26, "P1 " + cavers[0].Score, Suit);
            Strip(d, 36, "P2 " + cavers[1].Score, Seat2);
            var (a, b) = (cavers[0].Score, cavers[1].Score);
            Strip(d, 48, a > b ? "P1 WINS" : b > a ? "P2 WINS" : "DRAW", blink ? Gold : FxView.Scale(Gold, 0.5f));
        }
        else if (Won)
        {
            Strip(d, 10, Mine.Depth(depth).Name, tick % 20 < 12 ? Gold : Color.White);
            Strip(d, 18, "CLEAR", tick % 20 < 12 ? Gold : Color.White);
            Strip(d, 30, "SCORE " + c.Score, Color.White);
            Strip(d, 40, $"GEMS {Gems} OF {Mine.TotalGems}", Crystal);
            Strip(d, 50, $"LIT {lit.Count} OF {Mine.Rooms.Length}", Flame);
        }
        else
        {
            Strip(d, 22, "GAME OVER", Color2(0xff3b30));
            Strip(d, 32, "SCORE " + c.Score, Color.White);
            Strip(d, 42, $"ROOMS {seen.Count} OF {Mine.Rooms.Length}", Bone);
        }
    }
}
