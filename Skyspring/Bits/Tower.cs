namespace Skyspring.Bits;

public enum LedgeKind
{
    Ground,
    /// <summary>Green: stays put, bounce on it as often as you like.</summary>
    Solid,
    /// <summary>Blue: slides from side to side.</summary>
    Slider,
    /// <summary>Cream: breaks after one bounce.</summary>
    Cloud,
}

public class Ledge
{
    public float X;
    public float Y;
    public int W;
    public LedgeKind Kind;
    /// <summary>What the course builder made, before any rival turned it to cloud.</summary>
    public LedgeKind Built;
    public float Vx;
    public bool Spring;
    public bool Falling;
    public float FallV;
    public int Squash;
    /// <summary>Position in the climb: the course builder places each ledge within reach of the one before.</summary>
    public int Index;
    public bool Sabotaged;
    public float Center => X + W / 2f;
}

public class Star
{
    public float X, Y;
}

public class Crow
{
    public float X, Y, Vx, FallV;
    public bool Dead;
}

public class Pebble
{
    public float X, Y;
}

public struct TowerInput
{
    public bool Left, Right, Flutter, Rocket, Pebble;
}

public enum TowerEvent
{
    Bounce,
    Spring,
    CloudBreak,
    Flutter,
    Rocket,
    RocketDone,
    Star,
    RocketReady,
    Pebble,
    CrowStomped,
    CrowShot,
    CrowSmashed,
    Hit,
    Fogged,
    Gone,
}

public enum PipState
{
    Flying,
    /// <summary>Hit by a crow or caught by the fog: no control, dropping off the bottom.</summary>
    Tumbling,
    /// <summary>Off the bottom of the screen: the run is over.</summary>
    Gone,
}

/// <summary>
/// One tower of sky and the creature bouncing up it: physics, the course builder, crows, stars, pebbles,
/// and in a duel the fog rising from below. World y grows downward like the screen and the climb goes
/// into negative y; <see cref="Cam"/> is the world y of the screen's top row. Everything here comes from
/// the seed and the inputs, so two towers with the same seed are the same climb. Effects live elsewhere.
/// </summary>
public class Tower
{
    public const float Gravity = 0.12f, BounceVy = -2.9f, SpringVy = -4.6f, FlutterVy = -2.2f, RocketVy = -3.1f, MaxFall = 3f;
    public const float Accel = 0.14f, Friction = 0.84f, MaxVx = 1.1f;
    public const int PipW = 4, PipH = 5, GroundY = 60, CamLead = 26, ScreenH = 64;
    public const int MaxGap = 30, RocketTicks = 70, RocketCost = 50, MaxPebbles = 2;
    public const float PebbleSpeed = 2.6f;
    public static readonly (int Metres, string Name)[] Zones = { (0, "ROOFTOPS"), (80, "CLOUD SEA"), (220, "STORM BELT"), (380, "STARFIELD") };

    private static readonly float[] ReachByGap = BuildReach();

    private readonly Random build;
    private float genY;
    private Ledge? last;
    private int nextIndex = 1;

    public Tower(int width, int seed, bool fog = false, bool crows = true)
    {
        Width = width;
        Fog = fog;
        Crows = crows;
        build = new Random(seed);
        Ledges.Add(new Ledge { X = 0, Y = GroundY, W = width, Kind = LedgeKind.Ground, Built = LedgeKind.Ground });
        // The first ledge sits against the right edge, so the quickest way up is out of the left side.
        var first = width < 64 ? 7 : 10;
        last = new Ledge { X = width - first, Y = 44, W = first, Kind = LedgeKind.Solid, Built = LedgeKind.Solid, Index = nextIndex++ };
        Ledges.Add(last);
        genY = last.Y;
        PipX = width / 2f - 2;
        PipY = GroundY - PipH;
        Vy = BounceVy;
        FogY = GroundY + 30;
        Generate();
    }

    public int Width { get; }
    public bool Fog { get; }
    public bool Crows { get; }

    public readonly List<Ledge> Ledges = new();
    public readonly List<Star> Stars = new();
    public readonly List<Crow> CrowList = new();
    public readonly List<Pebble> Pebbles = new();

    public float PipX, PipY, Vx, Vy;
    public int Face = 1;
    public bool FlutterReady = true;
    public int Rocket, Fuel, Ticks, StarsTaken, CrowsDowned;
    public PipState State = PipState.Flying;
    public float Cam;
    public float FogY;
    /// <summary>The ledge Pip last bounced on.</summary>
    public Ledge? LastLedge;
    /// <summary>Best height reached, in metres (4 pixels to the metre).</summary>
    public int Height;

    public bool Flying => State == PipState.Flying;
    public int ZoneIndex => Zones.Count(z => Height >= z.Metres) - 1;
    public static float MetresAt(float worldY) => (GroundY - PipH - worldY) / 4f;

    /// <summary>
    /// How far Pip can get sideways, from a standing bounce, before dropping back past a ledge
    /// <paramref name="gap"/> pixels higher. The course builder keeps every next ledge inside it.
    /// </summary>
    public static float Reach(int gap) => ReachByGap[Math.Clamp(gap, 0, ReachByGap.Length - 1)];

    private static float[] BuildReach()
    {
        var reach = new float[MaxGap + 6];
        for (var gap = 0; gap < reach.Length; gap++)
        {
            float y = 0, vy = BounceVy, x = 0, vx = 0;
            var best = -1f;
            for (var t = 0; t < 200; t++)
            {
                vx = Math.Min(vx + Accel, MaxVx);
                x += vx;
                var old = y;
                vy = Math.Min(vy + Gravity, MaxFall);
                y += vy;
                if (vy > 0 && old <= -gap && y >= -gap) { best = x; break; }
            }
            reach[gap] = best;
        }
        return reach;
    }

    // ---------- The course builder ----------

    public void Generate()
    {
        while (genY > Cam - 28) AddLedge();
    }

    private float R() => (float)build.NextDouble();

    private void AddLedge()
    {
        var prev = last!;
        var h = MetresAt(genY);
        var d = Math.Min(1f, h / 400f);
        var wide = Width >= 64;
        var gap = (int)MathF.Round(7 + R() * (7 + d * (MaxGap - 14)));
        gap = Math.Clamp(gap, 6, MaxGap);
        var y = prev.Y - gap;
        var w = wide ? Math.Max(5, (int)MathF.Round(11 - d * 5 + R() * 2)) : Math.Max(4, (int)MathF.Round(8 - d * 3 + R() * 1.5f));
        var roll = R();
        var kind = LedgeKind.Solid;
        // Never a slider straight after a cloud: you get one bounce on a cloud, so the next ledge must stay put.
        if (h > 25 && roll < 0.06f + 0.3f * d && prev.Built != LedgeKind.Cloud) kind = LedgeKind.Slider;
        else if (h > 60 && roll < 0.1f + 0.45f * d) kind = LedgeKind.Cloud;

        float x;
        var place = R() * 2 - 1;
        if (kind == LedgeKind.Slider || prev.Built == LedgeKind.Slider || prev.Kind == LedgeKind.Ground)
        {
            // A slider sweeps the whole width, and from one (or the ground) you can wait and line up.
            x = (place * 0.5f + 0.5f) * (Width - w);
        }
        else
        {
            // From anywhere on the last ledge to anywhere over this one, with room to spare.
            var slack = Reach(gap) + (w + 3) / 2f - 1 - prev.W / 2f;
            var dx = place * Math.Max(0, slack) * 0.85f;
            x = Math.Clamp(Wrap(prev.Center + dx) - w / 2f, 0, Width - w);
            if (WrapDistance(x + w / 2f, prev.Center) > Math.Max(0, slack)) x = Math.Clamp(prev.Center - w / 2f, 0, Width - w);
        }

        var ledge = new Ledge
        {
            X = x, Y = y, W = w, Kind = kind, Built = kind, Index = nextIndex++,
            Vx = kind == LedgeKind.Slider ? (R() < 0.5f ? -1 : 1) * (0.25f + d * 0.45f) : 0,
        };
        var springRoll = R();
        if (kind == LedgeKind.Solid && h > 8 && springRoll < 0.09f) ledge.Spring = true;
        Ledges.Add(ledge);
        last = ledge;
        genY = y;

        var starRoll = R();
        var starAt = R();
        if (starRoll < 0.2f) Stars.Add(new Star { X = Math.Clamp(x + w / 2f - 1 + (starAt * 9 - 4), 0, Width - 3), Y = y - 9 });
        var crowRoll = R();
        var crowAt = R();
        var crowDir = R();
        var crowChance = (0.035f + 0.06f * d) * (wide ? 1 : 0.6f);
        if (Crows && h > (Fog ? 30 : 90) && crowRoll < crowChance)
            CrowList.Add(new Crow { X = crowAt * (Width - 4), Y = y - 12, Vx = (crowDir < 0.5f ? -1 : 1) * (0.3f + d * 0.45f) * (wide ? 1 : 0.75f) });
    }

    /// <summary>
    /// A rival downed a crow: the next few solid ledges above Pip turn to cloud. A ledge followed by a
    /// slider is left alone, since you need to bounce on it more than once to wait for the slider.
    /// </summary>
    public int Sabotage(int count)
    {
        var turned = 0;
        var ahead = Ledges.Where(l => !l.Falling && l.Y < PipY + PipH - 2).OrderByDescending(l => l.Y).ToList();
        foreach (var l in ahead)
        {
            if (turned == count) break;
            if (l.Kind != LedgeKind.Solid || l.Spring) continue;
            var next = Ledges.FirstOrDefault(n => n.Index == l.Index + 1);
            if (next == null || next.Built == LedgeKind.Slider) continue;
            l.Kind = LedgeKind.Cloud;
            l.Sabotaged = true;
            turned++;
        }
        return turned;
    }

    public float Wrap(float x) => ((x % Width) + Width) % Width;

    public float WrapDistance(float a, float b)
    {
        var d = Math.Abs(Wrap(a) - Wrap(b));
        return Math.Min(d, Width - d);
    }

    private bool Overlap(float ax, float aw, float bx, float bw)
    {
        for (var k = -1; k <= 1; k++)
            if (ax + k * Width < bx + bw && ax + k * Width + aw > bx) return true;
        return false;
    }

    private static bool OverlapY(float ay, float ah, float by, float bh) => ay < by + bh && ay + ah > by;

    /// <summary>How fast the duel's fog climbs, in pixels a tick: slow at first, then gaining.</summary>
    public static float FogSpeed(int ticks) => Math.Min(0.3f, 0.06f + ticks / 60f / 10f * 0.012f);

    // ---------- One tick ----------

    public void Step(TowerInput input, List<(TowerEvent Event, float X, float Y)>? events)
    {
        Ticks++;
        foreach (var l in Ledges)
        {
            if (l.Squash > 0) l.Squash--;
            if (l.Falling)
            {
                l.FallV += 0.1f;
                l.Y += l.FallV;
                continue;
            }
            if (l.Kind != LedgeKind.Slider) continue;
            l.X += l.Vx;
            if (l.X < 0 || l.X + l.W > Width)
            {
                l.Vx = -l.Vx;
                l.X = Math.Clamp(l.X, 0, Width - l.W);
            }
        }
        foreach (var c in CrowList)
        {
            if (c.Dead)
            {
                c.FallV += 0.1f;
                c.Y += c.FallV;
                continue;
            }
            c.X += c.Vx;
            if (c.X < -6) c.X += Width + 6;
            if (c.X > Width) c.X -= Width + 6;
        }
        foreach (var p in Pebbles)
        {
            p.Y -= PebbleSpeed;
            foreach (var c in CrowList)
            {
                if (c.Dead || !Overlap(p.X, 1, c.X, 5) || !OverlapY(p.Y, 2, c.Y, 3)) continue;
                Down(c, TowerEvent.CrowShot, events);
                p.Y = float.NegativeInfinity;
                break;
            }
        }
        Pebbles.RemoveAll(p => p.Y < Cam - 4);
        if (Fog) FogY -= FogSpeed(Ticks);

        if (State != PipState.Flying)
        {
            Vy = Math.Min(Vy + Gravity, MaxFall);
            PipY += Vy;
            if (State == PipState.Tumbling && PipY > Cam + ScreenH + 2)
            {
                State = PipState.Gone;
                events?.Add((TowerEvent.Gone, PipX + 2, PipY));
            }
            Prune();
            return;
        }

        var dir = (input.Right ? 1 : 0) - (input.Left ? 1 : 0);
        if (dir != 0)
        {
            Vx += dir * Accel;
            Face = dir;
        }
        else Vx *= Friction;
        Vx = Math.Clamp(Vx, -MaxVx, MaxVx);
        PipX += Vx;
        if (PipX < -2) PipX += Width;
        if (PipX >= Width - 2) PipX -= Width;

        if (input.Pebble && Pebbles.Count < MaxPebbles)
        {
            Pebbles.Add(new Pebble { X = Wrap(PipX + 1.5f), Y = PipY - 1 });
            events?.Add((TowerEvent.Pebble, PipX + 1.5f, PipY - 1));
        }

        if (Rocket > 0)
        {
            Rocket--;
            Vy = RocketVy;
            if (Rocket == 0)
            {
                Vy = -1.4f;
                FlutterReady = true;
                events?.Add((TowerEvent.RocketDone, PipX + 2, PipY + 2));
            }
        }
        else
        {
            if (input.Rocket && Fuel >= RocketCost)
            {
                Fuel -= RocketCost;
                Rocket = RocketTicks;
                Vy = RocketVy;
                events?.Add((TowerEvent.Rocket, PipX + 2, PipY + 3));
            }
            else
            {
                if (input.Flutter && FlutterReady && Vy > -1.8f)
                {
                    Vy = FlutterVy;
                    FlutterReady = false;
                    events?.Add((TowerEvent.Flutter, PipX + 2, PipY + 3));
                }
                Vy = Math.Min(Vy + Gravity, MaxFall);
            }
        }

        var oldFeet = PipY + PipH;
        PipY += Vy;
        var feet = PipY + PipH;
        if (Vy > 0 && Rocket == 0)
        {
            foreach (var l in Ledges)
            {
                if (l.Falling || oldFeet > l.Y + 0.01f || feet < l.Y || !Overlap(PipX + 0.5f, 3, l.X, l.W)) continue;
                PipY = l.Y - PipH;
                Bounce(l, events);
                break;
            }
        }

        foreach (var s in Stars)
        {
            if (!Overlap(PipX, PipW, s.X, 3) || !OverlapY(PipY, PipH, s.Y, 3)) continue;
            s.Y = float.PositiveInfinity;
            StarsTaken++;
            var before = Fuel;
            Fuel = Math.Min(100, Fuel + 25);
            events?.Add((before < RocketCost && Fuel >= RocketCost ? TowerEvent.RocketReady : TowerEvent.Star, s.X + 1, PipY));
        }
        Stars.RemoveAll(s => float.IsPositiveInfinity(s.Y));

        foreach (var c in CrowList)
        {
            if (c.Dead || !Overlap(PipX, PipW, c.X, 5) || !OverlapY(PipY, PipH, c.Y, 3)) continue;
            if (Rocket > 0) Down(c, TowerEvent.CrowSmashed, events);
            else if (Vy > 0 && PipY + PipH <= c.Y + 2.5f)
            {
                Down(c, TowerEvent.CrowStomped, events);
                Vy = BounceVy;
                FlutterReady = true;
            }
            else
            {
                Knock(TowerEvent.Hit, events);
                break;
            }
        }

        if (Fog && State == PipState.Flying && PipY + PipH - 1 > FogY) Knock(TowerEvent.Fogged, events);

        var target = PipY - CamLead;
        if (State == PipState.Flying && target < Cam) Cam += (target - Cam) * 0.25f;
        Height = Math.Max(Height, (int)MetresAt(PipY));
        if (PipY > Cam + ScreenH + 2)
        {
            State = PipState.Gone;
            events?.Add((TowerEvent.Gone, PipX + 2, PipY));
        }
        Prune();
        Generate();
    }

    private void Bounce(Ledge l, List<(TowerEvent, float, float)>? events)
    {
        LastLedge = l;
        var springX = l.X + l.W / 2 - 1;
        if (l.Spring && Overlap(PipX, PipW, springX, 3))
        {
            Vy = SpringVy;
            l.Squash = 8;
            events?.Add((TowerEvent.Spring, PipX + 2, l.Y));
        }
        else
        {
            Vy = BounceVy;
            events?.Add((TowerEvent.Bounce, PipX + 2, l.Y));
        }
        FlutterReady = true;
        if (l.Kind != LedgeKind.Cloud) return;
        l.Falling = true;
        events?.Add((TowerEvent.CloudBreak, l.Center, l.Y));
    }

    private void Down(Crow c, TowerEvent how, List<(TowerEvent, float, float)>? events)
    {
        c.Dead = true;
        c.FallV = -1;
        CrowsDowned++;
        events?.Add((how, c.X + 2, c.Y + 1));
    }

    private void Knock(TowerEvent why, List<(TowerEvent, float, float)>? events)
    {
        State = PipState.Tumbling;
        Vy = -1.6f;
        Vx = 0;
        Rocket = 0;
        events?.Add((why, PipX + 2, PipY));
    }

    private void Prune()
    {
        var bottom = Cam + ScreenH + 16;
        Ledges.RemoveAll(l => l.Y > bottom);
        CrowList.RemoveAll(c => c.Y > bottom);
        Stars.RemoveAll(s => s.Y > bottom);
    }
}
