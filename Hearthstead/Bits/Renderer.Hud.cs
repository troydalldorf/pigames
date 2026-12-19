namespace Hearthstead.Bits;

public sealed partial class Renderer
{
    private static readonly Rgb Grey = new(220, 220, 215), BlueText = new(120, 170, 255), Cyan = new(90, 245, 235);

    /// <summary>A seat's whole view during a round: the scene, the HUD, and the cards between.</summary>
    public void Seat(Round r, Player p, Canvas to)
    {
        if (r.Kind == GameKind.HideAndSeek && r.Phase == RoundPhase.Play && Blackout(r, p, to)) return;
        Scene(r, p, to);
        if (p.Splat > 0 && r.Rival(p) is { } by) Splotches(to, Round.Colors[by.Id], Math.Min(1, p.Splat * 1.6));
        switch (r.Phase)
        {
            case RoundPhase.Intro:
                to.Shade(.4f);
                to.Card(Intro(r, p, to.H));
                return;
            case RoundPhase.Half:
                to.Shade(.35f);
                to.Card((r.Result[0], Round.Warm), (r.Result[1], Round.White), (r.Result[2], Round.Colors[1]));
                return;
            case RoundPhase.Play:
                Hud(r, p, to);
                return;
        }
    }

    /// <summary>
    /// Both seats see the whole panel, so the seeker's half is dark while the other hides, and in a
    /// two-player game the hider's half is dark while they're being looked for, but for a heartbeat.
    /// </summary>
    private static bool Blackout(Round r, Player p, Canvas to)
    {
        var hider = p.Id == r.Hider;
        if (!r.Seeking && !hider)
        {
            to.Clear();
            to.Card(("NO PEEKING!", new Rgb(255, 120, 90)), ($"{Math.Ceiling(r.Length - r.Time):0}", Round.White));
            return true;
        }
        if (!r.Seeking || !hider || r.Humans < 2) return false;
        to.Clear();
        double size = r.Beat > 0 ? 7 : 5;
        var c = r.Beat > 0 ? new Rgb(255, 60, 70) : new Rgb(110, 20, 34);
        for (var y = -9; y < 10; y++)
        for (var x = -9; x < 10; x++)
        {
            double a = x / size, b = -y / size + .1, q = a * a + b * b - .6;
            if (q * q * q - a * a * b * b * b * 1.3 < 0) to.Put(32 + x, to.H / 2 - 4 + y, c);
        }
        to.Centered($"{Math.Ceiling(r.Length - r.Time):0}", to.H - 7, Grey);
        return true;
    }

    private static readonly (string, Rgb) Look = ("HOLD BLUE LOOKS", new Rgb(150, 160, 190));

    private static (string, Rgb)[] Intro(Round r, Player p, int h)
    {
        switch (r.Kind)
        {
            case GameKind.GoldRush:
                var order = Blocks.Ores.Where(o => r.Order[o] > 0).Select(o => ($"{r.Order[o]} {Blocks.OreName(o)}", Round.OreColor(o)));
                var head = h < 64 ? new[] { ("BRING HOME", Round.Warm) } : new[] { ("GOLD RUSH", new Rgb(255, 206, 60)), ("GREEN DIGS", Round.White), ("BRING HOME", Round.White), Look };
                return head.Concat(order).ToArray();
            case GameKind.Paintball:
                return h < 64 ? new[] { ("PAINTBALL", Round.Colors[0]), ("GREEN SHOOTS", Round.White), ("BLUE BUILDS", BlueText) }
                    : new[] { ("PAINTBALL", Round.Colors[0]), ("GREEN SHOOTS", Round.White), ("BLUE BUILDS", BlueText), ("RED JUMPS", new Rgb(255, 110, 100)), ("MOST HITS WINS", Cyan), Look };
            case GameKind.HideAndSeek:
                return p.Id == r.Hider ? new[] { ("YOU HIDE", Round.Good), ("AIM AT A BLOCK", Round.White), ("BLUE COPIES IT", BlueText), Look }
                    : new[] { ("YOU SEEK", Round.Warm), ("HIT OR DIG", Round.White), ("TO CATCH THEM", Round.White), Look };
            default:
                return h < 64 ? new[] { ("NIGHT RAID", new Rgb(190, 160, 255)), ("SAVE THE FIRE", new Rgb(255, 150, 60)), ("BUILD FIRST!", Round.White), Look }
                    : new[] { ("NIGHT RAID", new Rgb(190, 160, 255)), ("SAVE THE FIRE", new Rgb(255, 150, 60)), ("25 SEC TO BUILD", Round.White), ("BLUE BUILDS", BlueText), ("GREEN HITS", Round.Good), Look };
        }
    }

    private static void Splotches(Canvas to, Rgb c, double size)
    {
        foreach (var (x, y, r) in new[] { (20, .3, 11), (44, .55, 14), (10, .8, 9), (33, .15, 7), (56, .2, 8), (28, .75, 10) })
            for (var j = -r; j <= r; j++)
            for (var i = -r; i <= r; i++)
                if (Math.Sqrt(i * i + j * j) < r * size + Math.Sin(i * 2 + j) * .8) to.Put(x + i, (int)(y * to.H) + j, c.Times(.8));
    }

    private static readonly (int X, int Y)[] FlameShape = { (1, 2), (0, 3), (1, 3), (0, 4), (1, 4), (2, 4), (0, 5), (1, 5), (2, 5), (1, 6) };

    private static void Hud(Round r, Player p, Canvas to)
    {
        var h = to.H;
        var foot = h - 6;
        var q = r.Rival(p);
        var raid = r.Kind == GameKind.NightRaid;
        // Time left, along the top edge.
        var left = raid ? r.Night ? 1 - (r.Time - Round.BuildSeconds) / Round.RaidSeconds : 1 - r.Time / Round.BuildSeconds : 1 - r.Time / r.Length;
        var bar = r.Night ? new Rgb(120, 100, 255) : r.Length - r.Time < 10 ? new Rgb(255, 90, 50) : new Rgb(255, 214, 90);
        for (var x = 0; x < 64; x++) to.Put(x, 0, x < Math.Round(64 * left) ? bar : new Rgb(16, 16, 16));

        switch (r.Kind)
        {
            case GameKind.GoldRush or GameKind.Paintball:
                int Score(Player s) => r.Kind == GameKind.GoldRush ? s.Banked.Sum() : s.Points;
                to.Text($"{Score(p)}", 1, 2, Round.Colors[p.Id]);
                to.Text($"{Score(q!)}", -1, 2, Round.Colors[q!.Id]);
                break;
            case GameKind.HideAndSeek:
                to.Text(p.Id == r.Hider ? "HIDE" : "SEEK", 1, 2, p.Id == r.Hider ? Round.Good : Round.Warm);
                to.Text($"{Math.Ceiling(r.Length - r.Time):0}", -1, 2, Round.White);
                if (p.Id == r.Hider && r.Seeking && r.Beat > 0)
                    for (var y = 1; y < h; y++)
                    {
                        to.Put(0, y, new Rgb(255, 50, 60));
                        to.Put(63, y, new Rgb(255, 50, 60));
                    }
                break;
            default:
                to.Dim(0, 1, r.Flames * 4 + 1, 7, .25f);
                for (var i = 0; i < r.Flames; i++)
                    foreach (var (x, y) in FlameShape) to.Put(1 + i * 4 + x, y, y > 3 && x == 1 ? new Rgb(255, 230, 130) : new Rgb(255, 110, 30));
                to.Text($"{r.Popped}", -1, 2, new Rgb(200, 170, 255));
                break;
        }

        if (r.Kind == GameKind.GoldRush)
        {
            // What's still to dig, by ore; a tick once there's enough.
            var x = 1;
            foreach (var o in Blocks.Ores)
            {
                if (r.Order[o] == 0) continue;
                var n = r.Need(p, o);
                to.Dim(x - 1, foot - 1, 10, 7, .22f);
                for (var j = 0; j < 4; j++)
                for (var i = 0; i < 4; i++) to.Put(x + i, foot + j, Round.OreColor(o).Times(n > 0 ? 1 : .35));
                if (n > 0) to.Text($"{n}", x + 5, foot, Round.White, 1);
                else
                    foreach (var (a, b) in new[] { (5, 2), (6, 3), (7, 1) }) to.Put(x + a, foot + b, new Rgb(90, 230, 120));
                x += 11;
            }
            if (p.Carried.Sum() is > 0 and var c) to.Text($"+{c}", -1, foot, Round.Warm);
        }
        else if (p.Item is { } item)
        {
            var block = item.Tool switch
            {
                Tool.Lamp => Blocks.Lantern,
                Tool.Wall => Blocks.Brick,
                _ => p.Masked ? p.MaskBlock : p.Target is { } t ? r.World.Cells[World.At(t.X, t.Y, t.Z)] : Blocks.Grass,
            };
            Icon(to, block, 1, foot);
            if (item.Tool == Tool.Mask) to.Text(p.Masked ? "HIDDEN" : "COPY", 8, foot, p.Masked ? Round.Good : Grey);
            else to.Text($"{item.Count}", 8, foot, Grey);
        }

        Marker(r, p, q, to);
        if (p.Target == null || r.Kind == GameKind.Paintball)
        {
            to.Put(31, h / 2, Round.White);
            to.Put(32, h / 2 - 1, Round.White);
            if (r.Kind == GameKind.Paintball)
            {
                to.Put(29, h / 2, Round.White);
                to.Put(34, h / 2 - 1, Round.White);
            }
        }
        if (p.Message != null) to.Centered(p.Message, h < 64 ? 13 : 17, p.MessageColor);
    }

    /// <summary>Arrows along the top towards home, the nearest ore still needed, the well, a rival or a ping.</summary>
    private static void Marker(Round r, Player p, Player? q, Canvas to)
    {
        double wellX = r.World.WellX + .5, x, z;
        Rgb c;
        if (r.Kind == GameKind.GoldRush && !r.HasAll(p))
        {
            // The ore first, so home is drawn over it. Nothing left on this side: down (or up) the well.
            if (p.Nearest >= 0)
            {
                var (ox, _, oz) = World.Where(p.Nearest);
                Arrow(p, ox + .5, oz + .5, Round.OreColor(r.World.Cells[p.Nearest]), to);
            }
            else Arrow(p, wellX, 24.5, Cyan, to);
            if (p.Carried.Sum() == 0) return;
        }
        if (r.World.HasHearth) (x, z, c) = p.Side < 0 ? (wellX, 24.5, Cyan) : (24.5, 24.5, new Rgb(255, 140, 40));
        else if (r.Kind == GameKind.Paintball) (x, z, c) = p.Side == q!.Side ? (q.X, q.Z, Round.Colors[q.Id]) : (wellX, 24.5, Grey);
        else if (p.Ping > 0 && p.Id != r.Hider) (x, z, c) = p.Side == q!.Side ? (q.X, q.Z, new Rgb(255, 90, 200)) : (wellX, 24.5, Cyan);
        else return;
        Arrow(p, x, z, c, to);
    }

    private static void Arrow(Player p, double x, double z, Rgb c, Canvas to)
    {
        var v = p.See();
        double dx = x - p.X, dz = z - p.Z, a = Math.Atan2(dx * v.Rx + dz * v.Rz, dx * v.Fx + dz * v.Fz);
        var at = 32 + (int)Math.Clamp(a / 1.2 * 30, -30, 30);
        to.Put(at, 9, c);
        for (var i = -1; i < 2; i++) to.Put(at + i, 10, c);
    }

    private static void Icon(Canvas to, byte block, int x0, int y0)
    {
        if (block == 0) return;
        var t = Blocks.Tex[Blocks.Face[block * 3 + 1]][2];
        to.Dim(x0 - 1, y0 - 1, 7, 7, .2f);
        for (var y = 0; y < 5; y++)
        for (var x = 0; x < 5; x++)
        {
            var k = (y * 4 / 5 * 4 + x * 4 / 5) * Blocks.Stride;
            to.Put(x0 + x, y0 + y, new Rgb(t[k] * 255, t[k + 1] * 255, t[k + 2] * 255));
        }
    }
}
