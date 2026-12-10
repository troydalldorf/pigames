using System.Drawing;
using Core.Display;
using Emberhold.Bits;
using static Emberhold.Bits.Art;

namespace Emberhold;

// Drawing. 1P fills the panel: a 7-row HUD, the backdrop down to row 37, and the road below it. Co-op draws
// two 64x32 views of the same fight (a 2-row HUD, a short backdrop, the road from row 12), player 1's on the
// near half and player 2's turned round on the far half, so both HUDs meet in the middle. Everything goes to a
// buffer first; the average frame stays dim (about 26-30 of 255).
public partial class EmberholdGame
{
    private readonly List<Spark> sparks = new();
    private readonly int[] view = new int[64 * 64], panel = new int[64 * 64];
    private string bannerText = "";
    private int bannerLeft, goLeft, shake;

    /// <summary>The mean brightness of the last frame drawn, 0 to 255, for the power checks.</summary>
    public float LastBrightness { get; private set; }
    /// <summary>The last frame drawn, as packed 0xRRGGBB, for tests and contact sheets.</summary>
    public int[] Frame => panel;

    private void Banner(string text, int ticks)
    {
        bannerText = text;
        bannerLeft = ticks;
    }

    private void Burst(float x, float z, float y, int c, int n)
    {
        for (var i = 0; i < n && sparks.Count < 260; i++)
            sparks.Add(new Spark { X = x, Z = z, Y = y, Vx = Rand(-.8f, .8f), Vy = Rand(.3f, 1.9f), Gr = .08f, T = (int)Rand(18, 32), C = c });
    }

    private void UpdateSparks()
    {
        if (shake > 0) shake--;
        foreach (var p in sparks)
        {
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vy -= p.Gr;
            if (p.Y < 0) { p.Y = 0; p.Vy = 0; }
            p.T--;
        }
        sparks.RemoveAll(p => p.T <= 0);
    }

    // ---------- the view being drawn

    private int vh, floorRow, hudRows, camX;
    private bool compact;

    private void Put(int x, int y, int c)
    {
        if (x < 0 || x >= 64 || y < 0 || y >= vh) return;
        view[y * 64 + x] = c;
    }

    /// <summary>For bodies: never paints over the HUD rows.</summary>
    private void PutB(int x, int y, int c)
    {
        if (y < hudRows) return;
        Put(x, y, c);
    }

    private void Add(int x, int y, int c)
    {
        if (x < 0 || x >= 64 || y < hudRows || y >= vh) return;
        var o = view[y * 64 + x];
        view[y * 64 + x] = C(R(o) + R(c), G(o) + G(c), B(o) + B(c));
    }

    private void Dim(int x, int y, float k)
    {
        if (x < 0 || x >= 64 || y < hudRows || y >= vh) return;
        view[y * 64 + x] = Scale(view[y * 64 + x], k);
    }

    private int Sx(float x) => (int)MathF.Round(x) - camX;
    private int Sy(float z, float y) => floorRow + (int)MathF.Round(z) - (int)MathF.Round(y);

    // ---------- the panel

    public void Draw(IDisplay display)
    {
        if (Phase == Phase.Select)
        {
            BeginView(64, 38, 7, false);
            DrawSelect();
            Array.Copy(view, panel, panel.Length);
        }
        else if (Mode == EmberholdMode.Coop)
        {
            BeginView(32, 12, 2, true);
            DrawView(Heroes[0]);
            Array.Copy(view, 0, panel, 32 * 64, 32 * 64);
            BeginView(32, 12, 2, true);
            DrawView(Heroes[1]);
            for (var y = 0; y < 32; y++)
            for (var x = 0; x < 64; x++)
                panel[(31 - y) * 64 + 63 - x] = view[y * 64 + x];
        }
        else
        {
            BeginView(64, 38, 7, false);
            DrawView(null);
            Array.Copy(view, panel, panel.Length);
        }
        long sum = 0;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var c = panel[y * 64 + x];
            sum += R(c) + G(c) + B(c);
            display.SetPixel(x, y, Color.FromArgb(R(c), G(c), B(c)));
        }
        LastBrightness = sum / (64f * 64 * 3);
    }

    private void BeginView(int height, int floor, int hud, bool small)
    {
        vh = height;
        floorRow = floor;
        hudRows = hud;
        compact = small;
        Array.Clear(view);
    }

    private void DrawView(Hero? own)
    {
        camX = (int)MathF.Round(Cam) + (shake > 0 ? (tick & 1) == 1 ? 1 : -1 : 0);
        switch (Stage.Theme)
        {
            case Theme.Cliffs: DrawCliffs(); break;
            case Theme.Fen: DrawFen(); break;
            default: DrawVillage(); break;
        }
        DrawWorld();
        if (Stage.Dark) Darken(own);
        DrawHud(own);
        DrawOverlays(own);
    }

    private void DrawWorld()
    {
        var free = Mounts.Where(m => m.Rider == null).ToList();
        var live = Heroes.Where(h => h.Alive).ToList();
        foreach (var it in Items) Shadow(it.X, it.Z, 1);
        foreach (var m in free) Shadow(m.X, m.Z, 5);
        foreach (var f in Foes)
        {
            if (f.St is FoeAct.Under) continue;
            Shadow(f.X, f.Z, f.Boss ? 5 : f.Ride != null ? 5 : f.Kind == FoeKind.Leech ? 2 : 3);
            if (f.Kind == FoeKind.GaleSister && f.Y > 6) Mark(f.X, f.Z, f.St == FoeAct.Dive ? C(255, 80, 40) : C(150, 160, 200));
            if (f.Kind == FoeKind.MireMother && f.St == FoeAct.Emerge) Bubbles(f);
        }
        foreach (var h in live) Shadow(h.X, h.Z, h.Ride != null ? 5 : 3);

        var order = new List<(float Z, Action Draw)>();
        foreach (var it in Items) order.Add((it.Z - .1f, () => DrawItem(it)));
        foreach (var m in free) order.Add((m.Z, () => DrawMount(m, Sx(m.X), Sy(m.Z, 0), null, false)));
        foreach (var f in Foes) order.Add((f.Z, () => DrawFoe(f, false)));
        foreach (var h in live) order.Add((h.Z + .01f, () => DrawHero(h)));
        foreach (var (_, draw) in order.OrderBy(o => o.Z)) draw();

        foreach (var z in Hazards)
        {
            int x = Sx(z.X), y = Sy(z.Z, z.Y);
            switch (z.Kind)
            {
                case HazKind.Shock:
                    PutB(x, y, C(255, 130, 40)); PutB(x, y - 1, C(220, 90, 20)); PutB(x, y - 2, (tick & 2) != 0 ? C(140, 50, 10) : C(90, 30, 5));
                    PutB(x - Math.Sign(z.Vx), y, C(140, 60, 20));
                    break;
                case HazKind.Stone:
                    PutB(x, y, C(170, 160, 140)); PutB(x - Math.Sign(z.Vx), y, C(70, 65, 60));
                    break;
                default:
                    PutB(x, y, C(225, 235, 255)); PutB(x - Math.Sign(z.Vx), y, C(130, 150, 190)); PutB(x - 2 * Math.Sign(z.Vx), y + 1, C(70, 80, 110));
                    break;
            }
        }
        foreach (var p in sparks)
        {
            int x = Sx(p.X), y = Sy(p.Z, p.Y);
            if (p.Glow) Add(x, y, p.C);
            else PutB(x, y, p.C);
        }
        if (spell != null) DrawSpell();
    }

    private void Shadow(float x, float z, int r)
    {
        int sx = Sx(x), y = Sy(z, 0) + 1;
        for (var i = -r; i <= r; i++) Dim(sx + i, y, .45f);
    }

    private void Mark(float x, float z, int c)
    {
        if ((tick >> 2 & 1) == 0) return;
        int sx = Sx(x), y = Sy(z, 0) + 1;
        foreach (var dx in new[] { -4, -3, 3, 4 }) PutB(sx + dx, y, c);
    }

    private void Bubbles(Foe f)
    {
        int sx = Sx(f.X), y = Sy(f.Z, 0);
        for (var k = 0; k < 6; k++)
        {
            var a = k * 1.05f + tick * .15f;
            PutB(sx + (int)MathF.Round(MathF.Cos(a) * 7), y + (int)MathF.Round(MathF.Sin(a) * 2), (tick + k) % 6 < 3 ? C(120, 170, 110) : C(60, 90, 60));
        }
    }

    // ---------- bodies

    private void Spr(string[] rows, int sx, int sy, int ax, int face, Dictionary<char, int> pal, bool flash, char? only = null)
    {
        var top = sy - rows.Length + 1;
        for (var r = 0; r < rows.Length; r++)
        {
            var row = rows[r];
            for (var i = 0; i < row.Length; i++)
            {
                var ch = row[i];
                if (only != null && ch != only) continue;
                if (!pal.TryGetValue(ch, out var c)) continue;
                PutB(face > 0 ? sx - ax + i : sx + ax - i, top + r, flash ? White : c);
            }
        }
    }

    private void Human(Pose pose, int sx, int sy, int face, Dictionary<char, int> pal, bool flash, Weapon w, Grip? grip, bool shield, bool eyes = false)
    {
        var rows = Rows(pose);
        int ax = pose == Pose.Down ? 6 : 4, top = sy - rows.Length + 1;
        (int, int) At(int i, int r) => (face > 0 ? sx - ax + i : sx + ax - i, top + r);
        if (eyes)
        {
            Spr(rows, sx, sy, ax, face, pal, false, 'e');
            return;
        }
        if (shield && pose != Pose.Down)
        {
            int oi = pose == Pose.Hurt ? 1 : 0, or = pose == Pose.Jump ? -1 : 0;
            for (var r = 5; r <= 8; r++)
            for (var i = 0; i <= 2; i++)
            {
                var (x, y) = At(i + oi, r + or);
                PutB(x, y, flash ? White : i == 1 && r is 6 or 7 ? C(190, 160, 90) : i == 0 || r is 5 or 8 ? C(100, 65, 30) : C(150, 95, 40));
            }
        }
        Spr(rows, sx, sy, ax, face, pal, flash);
        if (w == Weapon.None || pose == Pose.Down) return;
        var (hx, hy) = Hand(pose);
        var (X, Y) = At(hx, hy);
        foreach (var (dx, dy, k) in WeaponPixels(w, grip ?? GripOf(pose))) PutB(X + dx * face, Y + dy, flash ? White : WeaponColor(k));
    }

    private static Pose HeroPose(Hero h) => h.St switch
    {
        Act.Walk => (h.T >> 3 & 1) == 1 ? Pose.Walk : Pose.Stand,
        Act.Atk => h.T <= Spec(h.Kind).Combo[h.Ci].Wind ? Pose.Wind : Pose.Strike,
        Act.Jump => h.Air ? Pose.Strike : Pose.Jump,
        Act.Dash => Pose.Strike,
        Act.Hurt => Pose.Hurt,
        Act.Down => Pose.Down,
        Act.Cast => Pose.Wind,
        _ => Pose.Stand
    };

    private static Dictionary<char, int> PalOf(HeroKind k) => k == HeroKind.Hild ? PalHild : PalCorwen;

    private void DrawHero(Hero h)
    {
        if (h.Inv > 0 && h.St is not (Act.Down or Act.Cast) && (tick >> 2 & 1) == 1) return;
        var s = Spec(h.Kind);
        int sx = Sx(h.X), sy = Sy(h.Z, h.Y);
        if (h.Ride != null)
        {
            var top = DrawMount(h.Ride, sx, sy, h, false);
            Human(Pose.Jump, sx, top + 2, h.Face, PalOf(h.Kind), h.Flash > 0, s.Weapon, h.Ride.St == MountAct.Atk ? Grip.Fwd : Grip.Down, s.Shield);
            return;
        }
        Human(HeroPose(h), sx, sy, h.Face, PalOf(h.Kind), h.Flash > 0, s.Weapon, null, s.Shield);
    }

    private int DrawMount(Mount m, int sx, int sy, Body? rider, bool eyes)
    {
        var tusk = m.Kind == MountKind.Tusker;
        var frame = (m.St == MountAct.Atk || m.Moving) && (tick >> (m.St == MountAct.Atk ? 2 : 3) & 1) == 1;
        var rows = tusk ? frame ? TuskB : TuskA : frame ? ScorB : ScorA;
        var flash = m.Flash > 0 || rider is { Flash: > 0 };
        Spr(rows, sx, sy, tusk ? 6 : 7, m.Face, tusk ? PalTusker : PalScorch, flash && !eyes, eyes ? 'e' : null);
        var top = sy - rows.Length + 1;
        if (!eyes && m.St == MountAct.Wind && (tick >> 2 & 1) == 1) PutB(sx, top - 12, C(255, 60, 30));
        return top;
    }

    private static Dictionary<char, int> PalOf(FoeKind k) => k switch
    {
        FoeKind.Spear => PalSpear, FoeKind.Rider => PalRider, FoeKind.Slinger => PalSlinger, FoeKind.GaleSister => PalGale, _ => PalGrunt
    };

    private void DrawFoe(Foe f, bool eyes)
    {
        if (!eyes && f.St == FoeAct.Die && f.T < 30 && (tick >> 2 & 1) == 1) return;
        int sx = Sx(f.X), sy = Sy(f.Z, f.Y);
        var flash = f.Flash > 0 && !eyes;
        char? only = eyes ? 'e' : null;
        switch (f.Kind)
        {
            case FoeKind.Imp:
                Spr((f.T >> 2 & 1) == 1 ? ImpRun : Imp, sx, sy, 3, f.Face, f.St == FoeAct.Flee ? PalImpRun : PalImp, flash, only);
                return;
            case FoeKind.Leech:
                Spr(f.St == FoeAct.Die || (f.T >> 3 & 1) == 0 ? Leech : LeechB, sx, sy, 3, f.Face, PalLeech, flash, only);
                return;
            case FoeKind.Kilnwarden:
                if (f.St == FoeAct.Die) { if (!eyes) Spr(Down, sx, sy, 6, f.Face, PalKiln, flash); return; }
                DrawKiln(f, sx, sy, flash, only);
                return;
            case FoeKind.MireMother:
                DrawMire(f, sx, sy, flash, only);
                return;
            case FoeKind.GaleSister:
                DrawGale(f, sx, sy, flash, eyes);
                return;
        }
        var w = Of(f.Kind).Weapon;
        if (f.Ride != null)
        {
            var top = DrawMount(f.Ride, sx, sy, f, eyes);
            Human(Pose.Jump, sx, top + 2, f.Face, PalOf(f.Kind), flash, w, f.Ride.St is MountAct.Atk or MountAct.Wind ? Grip.Up : Grip.Down, false, eyes);
            return;
        }
        var pose = f.St switch
        {
            FoeAct.Walk => (f.T >> 3 & 1) == 1 ? Pose.Walk : Pose.Stand,
            FoeAct.Wind => w is Weapon.Spear ? Pose.Stand : Pose.Wind,
            FoeAct.Strike => Pose.Strike,
            FoeAct.Hurt => Pose.Hurt,
            FoeAct.Down or FoeAct.Die => Pose.Down,
            _ => Pose.Stand
        };
        Human(pose, sx, sy, f.Face, PalOf(f.Kind), flash, w, f.St == FoeAct.Wind ? Grip.Up : f.St == FoeAct.Strike ? Grip.Fwd : Grip.Down, false, eyes);
        if (!eyes && f.St == FoeAct.Wind && (tick >> 2 & 1) == 1) PutB(sx, sy - 13, C(255, 60, 30));
    }

    private void DrawKiln(Foe f, int sx, int sy, bool flash, char? only)
    {
        var pal = new Dictionary<char, int>(PalKiln) { ['o'] = (tick >> 3 & 1) == 1 ? C(255, 140, 30) : C(200, 70, 10) };
        Spr(Kiln, sx, sy, 7, f.Face, pal, flash, only);
        if (only != null) return;
        var dir = f.St is FoeAct.Wind or FoeAct.CWind ? 0 : f.St == FoeAct.Slam ? 1 : f.St == FoeAct.Charge ? 2 : 3;
        int top = sy - 17, hx = f.Face > 0 ? sx + 5 : sx - 5, hy = top + 10;
        foreach (var (dx, dy, k) in Maul(dir)) PutB(hx + dx * f.Face, hy + dy, flash ? White : k == 'w' ? C(100, 65, 35) : k == 'r' ? C(255, 120, 30) : C(80, 80, 92));
        if (f.St is FoeAct.Wind or FoeAct.CWind && (tick >> 2 & 1) == 1) PutB(sx, top - 2, C(255, 60, 30));
    }

    private static IEnumerable<(int, int, char)> Maul(int dir)
    {
        IEnumerable<(int, int, char)> Box(int x0, int x1, int y0, int y1)
        {
            for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
                yield return (x, y, x == (x0 + x1) >> 1 && y == (y0 + y1) >> 1 ? 'r' : 'i');
        }
        return dir switch
        {
            0 => Enumerable.Range(1, 9).Select(i => (0, -i, 'w')).Concat(Box(-2, 2, -12, -10)),
            1 => new[] { (1, 1, 'w'), (2, 2, 'w'), (3, 3, 'w'), (4, 4, 'w') }.Concat(Box(4, 7, 5, 7)),
            2 => new[] { (1, 0, 'w'), (2, 0, 'w'), (3, 0, 'w'), (4, 0, 'w') }.Concat(Box(5, 7, -2, 2)),
            _ => new[] { (1, 1, 'w'), (1, 2, 'w'), (1, 3, 'w'), (1, 4, 'w') }.Concat(Box(0, 2, 5, 7))
        };
    }

    private void DrawGale(Foe f, int sx, int sy, bool flash, bool eyes)
    {
        var pose = f.St switch
        {
            FoeAct.Wind or FoeAct.Fan => Pose.Wind,
            FoeAct.Strike => Pose.Strike,
            FoeAct.Rise or FoeAct.Hover or FoeAct.Dive => Pose.Jump,
            FoeAct.Down or FoeAct.Die => Pose.Down,
            FoeAct.Walk => (f.T >> 3 & 1) == 1 ? Pose.Walk : Pose.Stand,
            _ => Pose.Stand
        };
        if (!eyes && pose != Pose.Down && !(f.St == FoeAct.Die && f.T < 30 && (tick >> 2 & 1) == 1))
        {
            // Wings behind the body, beating faster in the air.
            var up = (tick >> (f.Y > 0 ? 2 : 4) & 1) == 1;
            var top = sy - Rows(pose).Length + 1;
            var wc = flash ? White : C(215, 220, 235);
            var wd = flash ? White : C(140, 150, 180);
            for (var k = 0; k < 7; k++)
            {
                var y = top + 3 + (up ? -k / 2 : k / 3);
                PutB(sx - f.Face * (2 + k), y, k > 4 ? wd : wc);
                PutB(sx - f.Face * (2 + k), y + 1, wd);
            }
        }
        Human(pose, sx, sy, f.Face, PalGale, flash, Weapon.Glaive, f.St == FoeAct.Wind ? Grip.Up : f.St == FoeAct.Strike ? Grip.Fwd : f.St == FoeAct.Dive ? Grip.Fwd : Grip.Down, false, eyes);
        if (!eyes && f.St is FoeAct.Wind or FoeAct.Fan && (tick >> 2 & 1) == 1) PutB(sx, sy - 13, C(255, 60, 30));
    }

    private void DrawMire(Foe f, int sx, int sy, bool flash, char? only)
    {
        if (f.St == FoeAct.Under)
        {
            if (only != null) return;
            for (var k = -3; k <= 3; k++)
                if ((k + (tick >> 3)) % 3 == 0) PutB(sx + k * 2, sy, C(70, 100, 70));
            return;
        }
        if (f.St == FoeAct.Emerge && f.T > 6) return;
        var sink = f.St == FoeAct.Sink ? (30 - f.T) / 3 : f.St == FoeAct.Emerge ? f.T : f.St == FoeAct.Die ? (50 - f.T) / 6 : 0;
        if (f.St == FoeAct.Die && f.T < 30 && (tick >> 2 & 1) == 1) return;
        // Draw raised by nothing and cut off below the mud line to sink her.
        var rows = sink > 0 ? Mire.Take(Math.Max(1, Mire.Length - sink)).ToArray() : Mire;
        Spr(rows, sx, sy, 9, f.Face, PalMire, flash, only);
        if (only != null) return;
        if (f.St == FoeAct.Strike)
        {
            var y = sy - 5;
            var len = 22 - Math.Abs(f.T - 7) * 2;
            for (var i = 9; i <= len; i++) PutB(sx + f.Face * i, y + (i > len - 2 ? 1 : 0), i > len - 2 ? C(240, 120, 140) : C(200, 70, 90));
        }
        if (f.St is FoeAct.Wind or FoeAct.Spawn && (tick >> 2 & 1) == 1) PutB(sx, sy - 13, C(255, 60, 30));
    }

    private void DrawItem(Item it)
    {
        if (it.T < 120 && (tick >> 2 & 1) == 1) return;
        int x = Sx(it.X), y = Sy(it.Z, it.Y) - 1;
        if (it.Kind == ItemKind.Ember)
        {
            var c = (tick >> 3 & 1) == 1 ? C(255, 150, 40) : C(220, 90, 20);
            PutB(x, y, c); PutB(x + 1, y, c); PutB(x, y - 1, C(255, 200, 90)); PutB(x + 1, y - 1, c);
        }
        else
        {
            PutB(x - 1, y, C(150, 70, 40)); PutB(x, y, C(170, 80, 45)); PutB(x + 1, y, C(150, 70, 40)); PutB(x, y - 1, C(170, 80, 45)); PutB(x + 2, y - 1, C(230, 225, 210));
        }
    }

    private void DrawSpell()
    {
        var sp = spell!;
        var l = sp.Lvl - 1;
        if (sp.Ring)
        {
            if (sp.T <= 46)
            {
                var r = RingRadius[l] * Math.Min(1, sp.T / 30f);
                var n = Math.Clamp((int)(r * 5), 24, 220);
                for (var a = 0; a < n; a++)
                {
                    var an = a / (float)n * MathF.PI * 2;
                    int x = Sx(sp.X + MathF.Cos(an) * r), y = Sy(sp.Z + MathF.Sin(an) * r * .5f, 0);
                    Add(x, y, C(200, 90, 20));
                    Add(x, y - 1, C(150, 50, 10));
                    if ((a * 7 + sp.T) % 3 == 0) Add(x, y - 2, C(90, 25, 0));
                }
            }
        }
        else if (sp.T is >= 22 and <= 44 && (sp.T & 2) != 0)
        {
            foreach (var f in sp.Targets)
            {
                var x = (float)Sx(f.X) + ((f.Id * 7 + sp.T) % 5 - 2);
                var yb = Sy(f.Z, 6);
                for (var y = hudRows; y <= yb; y++)
                {
                    x += ((y * 13 + f.Id + sp.T) % 5 - 2) * .5f;
                    PutB((int)MathF.Round(x), y, y % 3 != 0 ? C(170, 190, 255) : C(230, 240, 255));
                }
            }
        }
        if (sp.Lvl == 3 && sp.T is >= 28 and <= 36)
        {
            var c = sp.Ring ? C(36, 14, 2) : C(14, 18, 36);
            for (var y = hudRows; y < vh; y++)
            for (var x = 0; x < 64; x++) Add(x, y, c);
        }
    }

    // ---------- backdrops

    private static float Hash(int n)
    {
        unchecked
        {
            var u = (uint)n;
            u = (u ^ (u >> 16)) * 0x45d9f3b;
            u = (u ^ (u >> 16)) * 0x45d9f3b;
            u ^= u >> 16;
            return u / 4294967296f;
        }
    }

    private int Wall => floorRow - 4;

    private void Sky(int top, int bottom, int c0, int c1)
    {
        for (var y = hudRows; y < Wall; y++)
        {
            var k = Math.Clamp((y - top) / (float)Math.Max(1, bottom - top), 0, 1);
            var c = C((int)(R(c0) + (R(c1) - R(c0)) * k * k), (int)(G(c0) + (G(c1) - G(c0)) * k), (int)(B(c0) + (B(c1) - B(c0)) * k));
            for (var x = 0; x < 64; x++) Put(x, y, c);
        }
        var so = (int)(camX * .05f);
        for (var y = hudRows; y < Wall - 10; y++)
        for (var x = 0; x < 64; x++)
            if (Hash((x + so) * 57 + y * 131) < .012f) Put(x, y, Hash(x * 3 + y + (tick >> 5)) < .2f ? C(40, 40, 60) : C(70, 70, 95));
    }

    private void Road(int near, int far, int speck)
    {
        for (var y = floorRow; y < vh; y++)
        {
            var k = (y - floorRow) / (float)(vh - floorRow);
            var b = C((int)(R(far) + (R(near) - R(far)) * k), (int)(G(far) + (G(near) - G(far)) * k), (int)(B(far) + (B(near) - B(far)) * k));
            for (var x = 0; x < 64; x++)
            {
                var st = Hash((int)MathF.Floor((x + camX) / 4f) * 13 + (y - floorRow) / 3 * 71 + 5);
                Put(x, y, st < .15f ? C(R(b) + R(speck), G(b) + G(speck), B(b) + B(speck)) : st > .95f ? Scale(b, .7f) : b);
            }
        }
    }

    private void DrawVillage()
    {
        Sky(hudRows, Wall, C(6, 5, 18), C(46, 14, 14));
        var ho = (int)(camX * .2f);
        for (var x = 0; x < 64; x++)
        {
            var wx = x + ho;
            var top = Wall - (compact ? 3 : 10) + (int)MathF.Round((compact ? 1 : 3) * MathF.Sin(wx * .09f) + (compact ? 1 : 2) * MathF.Sin(wx * .23f + 1));
            for (var y = Math.Max(top, hudRows); y < Wall; y++) Put(x, y, C(18, 11, 22));
        }
        var vo = (int)(camX * .5f);
        for (var x = 0; x < 64; x++)
        {
            var wx = x + vo;
            var seg = (int)MathF.Floor(wx / 22f);
            var lx = wx - seg * 22;
            var hw = 12 + (int)(Hash(seg * 7) * 6);
            var hx = lx - (int)(Hash(seg * 13) * (22 - hw));
            if (hx < 0 || hx >= hw) continue;
            var wallTop = Wall - (compact ? 2 : 7) + (int)(Hash(seg * 3) * (compact ? 1 : 3));
            var mid = (hw - 1) / 2f;
            var roof = compact ? .45f : .8f;
            var ry = Math.Min(wallTop, (int)MathF.Round(wallTop - mid * roof + MathF.Abs(hx - mid) * roof));
            for (var y = ry; y < Wall; y++)
            {
                var win = !compact && y >= wallTop + 2 && y <= wallTop + 3 && (hx is 3 or 4 || hx == hw - 4 || hx == hw - 5);
                if (y >= hudRows) Put(x, y, win ? Hash(seg + (tick >> 4)) < .3f ? C(80, 40, 8) : C(120, 60, 12) : y < wallTop ? C(46, 26, 20) : C(30, 20, 18));
            }
            if (Hash(seg * 11) < .65f)
            {
                var fh = 1 + (int)(Hash(wx * 7 + (tick >> 2)) * (compact ? 2 : 4));
                for (var k = 1; k <= fh; k++)
                    if (ry - k >= hudRows) Put(x, ry - k, k == 1 ? C(200, 120, 30) : k == 2 ? C(170, 60, 15) : C(100, 28, 6));
            }
        }
        Drift(C(210, 90, 10), true);
        for (var y = Wall; y < floorRow; y++)
        for (var x = 0; x < 64; x++)
        {
            var mortar = y == Wall + 1 || ((x + camX + (y > Wall + 1 ? 3 : 0)) % 6 + 6) % 6 == 0;
            Put(x, y, mortar ? C(16, 14, 20) : C(34, 30, 40));
        }
        Road(C(30, 30, 39), C(20, 20, 27), C(9, 9, 10));
    }

    /// <summary>Embers or spray drifting up (or across) the backdrop.</summary>
    private void Drift(int c, bool rising)
    {
        for (var i = 0; i < 9; i++)
        {
            var ph = (tick * .25f + Hash(i * 91) * 60) % 60;
            var x = ((Hash(i * 17) * 64 + MathF.Sin((tick + i * 40) * .05f) * 3 - camX * .5f) % 64 + 64) % 64;
            var y = rising ? Wall - 1 - ph * .45f * (Wall - hudRows) / 27f : hudRows + Hash(i * 5) * (Wall - hudRows);
            if (!rising) x = ((x + tick * (gustPhase == 2 ? 2.5f * gustDir : .2f)) % 64 + 64) % 64;
            if (y > hudRows) Put((int)MathF.Round(x), (int)MathF.Round(y), rising ? Scale(c, Math.Max(.3f, 1 - ph / 60)) : c);
        }
    }

    private void DrawCliffs()
    {
        var sea = Wall - (compact ? 3 : 9);
        Sky(hudRows, sea, C(10, 16, 32), C(56, 66, 86));
        // Far headlands.
        var ho = (int)(camX * .2f);
        for (var x = 0; x < 64; x++)
        {
            var wx = x + ho;
            var h = (int)MathF.Max(0, (compact ? 2 : 6) * MathF.Sin(wx * .05f) + (compact ? 1 : 3) * MathF.Sin(wx * .17f));
            for (var y = sea - h; y < sea; y++) if (y >= hudRows) Put(x, y, C(26, 30, 42));
        }
        // The sea, with whitecaps rolling in.
        var so = (int)(camX * .3f);
        for (var y = Math.Max(sea, hudRows); y < Wall; y++)
        for (var x = 0; x < 64; x++)
        {
            var cap = Hash((x + so + (tick >> 3) * (y % 2 == 0 ? 1 : -1)) / 3 * 29 + y * 7) < .07f;
            Put(x, y, cap ? C(100, 120, 140) : C(14, 30 + (y - sea) * 2, 52));
        }
        // Gust streaks across the sky.
        if (gustPhase == 2)
            for (var i = 0; i < 8; i++)
            {
                var y = hudRows + (int)(Hash(i * 31 + 3) * (floorRow - hudRows));
                var x = (int)((Hash(i * 13) * 64 + tick * 3f * gustDir) % 64 + 64) % 64;
                for (var k = 0; k < 4; k++) Add(x - k * gustDir, y, C(40, 45, 55));
            }
        // The cliff edge: turf over rock.
        for (var y = Wall; y < floorRow; y++)
        for (var x = 0; x < 64; x++)
        {
            var wx = x + camX;
            var grass = y == Wall && Hash(wx * 3) < .7f;
            Put(x, y, grass ? C(50, 80, 46) : ((wx + y * 2) % 5 + 5) % 5 == 0 ? C(22, 26, 28) : C(40, 46, 48));
        }
        Road(C(38, 44, 38), C(24, 30, 26), C(10, 12, 10));
    }

    private void DrawFen()
    {
        Sky(hudRows, Wall, C(3, 4, 8), C(12, 18, 16));
        // Dead trees.
        var to = (int)(camX * .5f);
        for (var x = 0; x < 64; x++)
        {
            var wx = x + to;
            var seg = (int)MathF.Floor(wx / 18f);
            var lx = wx - seg * 18 - (int)(Hash(seg * 5) * 10);
            var top = Wall - (compact ? 6 : 16) + (int)(Hash(seg * 9) * (compact ? 2 : 6));
            if (lx == 0) for (var y = Math.Max(top, hudRows); y < Wall; y++) Put(x, y, C(18, 22, 18));
            if (lx is -2 or -1 or 1 or 2 && !compact)
            {
                var by = top + 3 + Math.Abs(lx) * 2 + (int)(Hash(seg * 3) * 3) - (lx < 0 ? 2 : 0);
                if (by >= hudRows && by < Wall) Put(x, by, C(18, 22, 18));
            }
        }
        // Mist.
        for (var y = Wall - (compact ? 1 : 3); y < Wall; y++)
        for (var x = 0; x < 64; x++)
            if (Hash((x + camX / 3 + (tick >> 4)) / 4 * 17 + y) < .5f && y >= hudRows) view[y * 64 + x] = C(R(view[y * 64 + x]) + 10, G(view[y * 64 + x]) + 14, B(view[y * 64 + x]) + 12);
        // Reeds.
        for (var y = Wall; y < floorRow; y++)
        for (var x = 0; x < 64; x++)
        {
            var wx = x + camX;
            Put(x, y, Hash(wx * 7) < .45f || y >= floorRow - 1 ? C(30, 44, 26) : C(14, 18, 12));
        }
        Road(C(40, 34, 24), C(26, 22, 16), C(8, 7, 4));
        foreach (var p in Stage.Pools)
            for (var x = Sx(p.X0); x <= Sx(p.X1); x++)
            for (var z = (int)p.Z0; z <= (int)p.Z1; z++)
            {
                var edge = x == Sx(p.X0) || x == Sx(p.X1) || z == (int)p.Z0 || z == (int)p.Z1;
                var ripple = Hash((x + camX) * 3 + z * 11 + (tick >> 4)) < .08f;
                if (edge && Hash(x * 5 + z) < .5f) continue;
                Put(x, Sy(z, 0), ripple ? C(50, 70, 80) : C(16, 26, 34));
            }
        foreach (var lx in Stage.Lanterns)
        {
            var x = Sx(lx);
            if (x < -2 || x > 66) continue;
            for (var y = floorRow - 8; y < floorRow; y++) Put(x, y, C(50, 40, 30));
            var flick = Hash((int)lx + (tick >> 3)) < .25f ? .8f : 1f;
            var c = Scale(C(255, 190, 90), flick);
            Put(x, floorRow - 9, c);
            Put(x + 1, floorRow - 9, c);
            Put(x, floorRow - 10, Scale(c, .8f));
            Put(x + 1, floorRow - 10, Scale(c, .8f));
        }
    }

    /// <summary>Fenmire is dark: only the lanterns, fire and the heroes' own glow show what's there.
    /// Foes outside the light are only their eyes.</summary>
    private void Darken(Hero? own)
    {
        var lights = new List<(float X, float Y, float R, float K)>();
        foreach (var lx in Stage.Lanterns) lights.Add((Sx(lx) + .5f, floorRow - 9, compact ? 22 : 28, 1.1f));
        foreach (var h in Heroes.Where(h => h.Alive)) lights.Add((Sx(h.X), Sy(h.Z, h.Y) - 5, 15, h == own || own == null ? 1f : .8f));
        foreach (var p in sparks.Where(p => p.Glow || p.C == C(255, 140, 30))) lights.Add((Sx(p.X), Sy(p.Z, p.Y), 5, .5f));
        foreach (var it in Items.Where(i => i.Kind == ItemKind.Ember)) lights.Add((Sx(it.X), Sy(it.Z, it.Y), 4, .6f));
        foreach (var z in Hazards.Where(z => z.Kind == HazKind.Shock)) lights.Add((Sx(z.X), Sy(z.Z, 1), 6, .6f));
        var full = spell != null && (spell.Ring ? spell.T is >= 10 and <= 50 : spell.T is >= 22 and <= 44);
        if (full) return;
        for (var y = hudRows; y < vh; y++)
        for (var x = 0; x < 64; x++)
        {
            var light = .26f;
            foreach (var (lx, ly, r, k) in lights)
            {
                float dx = x - lx, dy = (y - ly) * 1.3f;
                var d2 = dx * dx + dy * dy;
                if (d2 >= r * r) continue;
                light += k * (1 - MathF.Sqrt(d2) / r);
                if (light >= 1) break;
            }
            if (light < 1) view[y * 64 + x] = Scale(view[y * 64 + x], light);
        }
        foreach (var f in Foes) DrawFoe(f, true);
        foreach (var m in Mounts.Where(m => m.Rider == null)) DrawMount(m, Sx(m.X), Sy(m.Z, 0), null, true);
    }

    // ---------- HUD and words

    private void Text(string s, int x, int y, int c)
    {
        foreach (var ch in s)
        {
            var g = Glyph(ch);
            if (g != null)
            {
                for (var i = 0; i < 15; i++) if (g[i] == '1') Put(x + i % 3 + 1, y + i / 3 + 1, Black);
                for (var i = 0; i < 15; i++) if (g[i] == '1') Put(x + i % 3, y + i / 3, c);
            }
            x += 4;
        }
    }

    private void TextC(string s, int y, int c) => Text(s, (64 - TextWidth(s)) / 2, y, c);

    private int EmberColor(Hero h) => SpellLevel(h.Embers) switch
    {
        3 => (tick >> 3 & 1) == 1 ? C(255, 200, 70) : C(255, 160, 40),
        2 => C(255, 120, 20),
        _ => C(200, 70, 10)
    };

    private void DrawHud(Hero? own)
    {
        for (var y = 0; y < hudRows; y++)
        for (var x = 0; x < 64; x++) Put(x, y, Black);
        var boss = Foes.FirstOrDefault(f => f.Boss && f.In);
        if (!compact)
        {
            foreach (var h in Heroes)
            {
                var s = Spec(h.Kind);
                var right = h.Seat == 1;
                for (var k = 0; k < s.Hp; k++)
                {
                    var x = right ? 62 - k * 2 : 1 + k * 2;
                    var c = h.Alive && k < h.Hp ? s.Bar : C(28, 28, 32);
                    Put(x, 1, c);
                    Put(x, 2, c);
                }
                EmberRow(h, right ? 62 : 1, 4, right ? -1 : 1);
                Text(h.Lives.ToString(), right ? 36 : 25, 1, h.Alive ? C(210, 200, 190) : C(70, 70, 70));
            }
            if (boss != null)
                for (var k = 0; k < 48; k++)
                {
                    var c = k < boss.Hp * 48 / boss.MaxHp ? C(220, 60, 30) : C(50, 15, 10);
                    Put(8 + k, 62, c);
                    Put(8 + k, 63, c);
                }
            return;
        }
        var me = own!;
        var spec = Spec(me.Kind);
        for (var k = 0; k < spec.Hp; k++)
        {
            var c = me.Alive && k < me.Hp ? spec.Bar : C(28, 28, 32);
            Put(1 + k * 2, 0, c);
            Put(1 + k * 2, 1, c);
        }
        for (var k = 0; k < 3; k++) Put(23 + k * 2, 0, k < me.Lives ? C(210, 200, 190) : C(40, 40, 44));
        EmberRow(me, 40, 0, 1);
        if (boss != null)
            for (var k = 0; k < 48; k++) Put(8 + k, 2, k < boss.Hp * 48 / boss.MaxHp ? C(220, 60, 30) : C(50, 15, 10));
    }

    private void EmberRow(Hero h, int x0, int y, int dir)
    {
        var lit = EmberColor(h);
        for (var k = 0; k < MaxEmbers; k++)
        {
            var x = x0 + dir * k * 3;
            var c = k < h.Embers ? lit : C(40, 16, 6);
            Put(x, y, c); Put(x + dir, y, c); Put(x, y + 1, c); Put(x + dir, y + 1, c);
        }
    }

    private void Shade()
    {
        for (var y = hudRows; y < vh; y++)
        for (var x = 0; x < 64; x++) view[y * 64 + x] = Scale(view[y * 64 + x], .4f);
    }

    private void DrawOverlays(Hero? own)
    {
        var top = compact ? 4 : 12;
        if (bannerLeft > 0 && Phase == Phase.Play) TextC(bannerText, top, C(255, 200, 120));
        else if (goLeft > 0 && (tick >> 4 & 1) == 1) Text("GO>", 49, top, C(255, 220, 140));
        if (Stage.Gusts && gustPhase > 0 && Phase == Phase.Play && (gustPhase == 2 || (tick >> 3 & 1) == 1))
        {
            var s = gustDir > 0 ? ">>>" : "<<<";
            Text(s, gustDir > 0 ? 50 : 3, compact ? 14 : 22, gustPhase == 2 ? C(200, 220, 240) : C(255, 200, 120));
        }
        if (own != null && !own.Alive && Phase == Phase.Play) TextC("OUT", compact ? 16 : 30, C(160, 150, 150));
        var score = FinalScore.ToString();
        switch (Phase)
        {
            case Phase.Tally:
                Shade();
                TextC("STAGE CLEAR", compact ? 5 : 18, C(255, 200, 120));
                TextC("BONUS " + TimeBonus, compact ? 13 : 30, C(220, 210, 200));
                TextC("SCORE " + score, compact ? 21 : 38, C(220, 210, 200));
                break;
            case Phase.Over:
                Shade();
                TextC("GAME OVER", compact ? 9 : 24, C(255, 120, 80));
                TextC("SCORE " + score, compact ? 18 : 34, C(220, 210, 200));
                break;
            case Phase.Won:
                Shade();
                TextC("VICTORY!", compact ? 5 : 16, C(255, 210, 110));
                TextC("FEN IS FREE", compact ? 13 : 26, C(200, 230, 170));
                TextC("SCORE " + score, compact ? 21 : 38, C(220, 210, 200));
                break;
        }
    }

    private void DrawSelect()
    {
        camX = 0;
        DrawVillage();
        Shade();
        TextC("CHOOSE YOUR HERO", 12, C(220, 205, 190));
        var kinds = new[] { HeroKind.Hild, HeroKind.Corwen };
        for (var i = 0; i < 2; i++)
        {
            var k = kinds[i];
            var x = i == 0 ? 18 : 46;
            var on = Choice == k;
            if (on) for (var dx = -6; dx <= 6; dx++) Put(x + dx, 49, C(255, 122, 34));
            Human(on && (tick >> 4 & 1) == 1 ? Pose.Strike : Pose.Stand, x, 47, i == 0 ? 1 : -1, PalOf(k), false, Spec(k).Weapon, null, Spec(k).Shield);
            var name = Spec(k).Name;
            Text(name, x - TextWidth(name) / 2, 52, on ? C(255, 220, 160) : C(110, 100, 95));
        }
        if ((tick >> 5 & 1) == 0) TextC("BLUE TO START", 58, C(150, 190, 255));
        for (var y = 0; y < hudRows; y++)
        for (var x = 0; x < 64; x++) Put(x, y, Black);
        TextC("EMBERHOLD", 1, C(243, 192, 90));
    }
}
