namespace Delvebound.Bits;

/// <summary>What a seat's camp shows a bot: the hero, where the cursor is, and the tier.</summary>
public readonly record struct CampView(Profile Profile, int Cursor, int Tier, int MaxTier, bool Ready, bool CanTier, int SalvageHold);

/// <summary>
/// Plays one seat like a decent but fallible person, for the sim: fights, dodges what it can see
/// coming, revives its partner, picks up its own loot and follows the trail. In camp it wears
/// better gear, melts what it doesn't need, enchants and readies up.
/// </summary>
public sealed class Bot
{
    private readonly Random r;
    private readonly float blunder;
    private int tick, chargeFor, dodgeCd, campWait;
    private bool redTap, wantRelic;
    private int[]? chestFlow;
    private Prop? chest;

    public Bot(Random r, float blunder = 0.1f)
    {
        this.r = r;
        this.blunder = blunder;
    }

    private static (int, int) Stick(float vx, float vy)
    {
        var l = MathF.Sqrt(vx * vx + vy * vy);
        if (l < 0.001f) return (0, 0);
        vx /= l;
        vy /= l;
        return (MathF.Abs(vx) > 0.38f ? Math.Sign(vx) : 0, MathF.Abs(vy) > 0.38f ? Math.Sign(vy) : 0);
    }

    public HeroInput Decide(Field f, int id)
    {
        tick++;
        var input = new HeroInput();
        if (id >= f.Heroes.Length) return input;
        var h = f.Heroes[id];
        if (h.Down || f.Over) return input;
        if (dodgeCd > 0) dodgeCd--;

        void Go(float x, float y)
        {
            (input.Dx, input.Dy) = Stick(x - h.X, y - h.Y);
            // Something solid in the way: walk the floor's way to the spot instead.
            if (f.Clear(h.X, h.Y, x, y) && !f.Blocked(h.X + input.Dx * 2.5f, h.Y + input.Dy * 2.5f, 1.4f)) return;
            int gx = (int)(x / Map.T), gy = (int)(y / Map.T);
            if (goFlow == null || goAt != (gx, gy))
            {
                goAt = (gx, gy);
                goFlow = f.Map.Flow(gx, gy);
            }
            if (goFlow[(int)(h.Y / Map.T) * f.Map.W + (int)(h.X / Map.T)] != int.MaxValue) FollowFlow(f, h, goFlow, ref input);
        }

        // A relic chord takes a tick to press cleanly.
        if (wantRelic)
        {
            wantRelic = false;
            input.Red = input.Green = true;
            return input;
        }

        // ---------- Dodging ----------
        if (h.RollCd == 0 && dodgeCd == 0 && r.NextDouble() > blunder * 0.5)
        {
            foreach (var g in f.Rings)
            {
                var d = MathF.Sqrt((h.X - g.X) * (h.X - g.X) + (h.Y - g.Y) * (h.Y - g.Y));
                var gap = d - g.R;
                if (gap > 0.5f && gap < 4.5f)
                {
                    (input.Dx, input.Dy) = Stick(g.X - h.X, g.Y - h.Y);
                    input.Blue = true;
                    dodgeCd = 20;
                    return input;
                }
            }
            foreach (var foe in f.Foes)
            {
                if (foe.Kind == FoeKind.Husk && foe.Wind is > 0 and < 16 && MathF.Abs(foe.X - h.X) < 13 && MathF.Abs(foe.Y - h.Y) < 13)
                {
                    (input.Dx, input.Dy) = Stick(h.X - foe.X, h.Y - foe.Y);
                    input.Blue = true;
                    dodgeCd = 20;
                    return input;
                }
            }
            foreach (var s in f.Shots)
            {
                if (s.Owner >= 0) continue;
                float ex = h.X - s.X, ey = h.Y - s.Y;
                if (ex * ex + ey * ey > 70) continue;
                if (ex * s.Vx + ey * s.Vy <= 0) continue;
                (input.Dx, input.Dy) = Stick(-s.Vy, s.Vx);
                input.Blue = true;
                dodgeCd = 25;
                return input;
            }
        }
        foreach (var k in f.Rocks)
            if (k.T < 40 && MathF.Abs(k.X - h.X) < 6 && MathF.Abs(k.Y - h.Y) < 6)
            {
                (input.Dx, input.Dy) = Stick(h.X - k.X + 0.1f, h.Y - k.Y);
                return input;
            }
        if (f.InCloud(h.X, h.Y))
        {
            var c = f.Clouds.OrderBy(c => (c.X - h.X) * (c.X - h.X) + (c.Y - h.Y) * (c.Y - h.Y)).First();
            (input.Dx, input.Dy) = Stick(h.X - c.X + 0.1f, h.Y - c.Y);
            return input;
        }

        // ---------- A partner down ----------
        var partner = f.Partner(h);
        if (partner is { Down: true })
        {
            var near = f.Foes.Where(o => o.Active && MathF.Abs(o.X - h.X) < 9 && MathF.Abs(o.Y - h.Y) < 9).ToList();
            if (MathF.Abs(partner.X - h.X) > 4 || MathF.Abs(partner.Y - h.Y) > 4) Go(partner.X, partner.Y);
            if (near.Count > 0) Swing(ref input);
            return input;
        }

        // ---------- Fighting ----------
        Foe? target = null;
        var best = float.MaxValue;
        foreach (var o in f.Foes)
        {
            if (!o.Active) continue;
            var d = MathF.Sqrt((o.X - h.X) * (o.X - h.X) + (o.Y - h.Y) * (o.Y - h.Y));
            if (o.Kind == FoeKind.Nest) d *= 0.8f;
            if (d < best) { best = d; target = o; }
        }
        if (target != null && best < 70)
        {
            var crowd = f.Foes.Count(o => o.Active && MathF.Abs(o.X - h.X) < 14 && MathF.Abs(o.Y - h.Y) < 14);
            if (h.RelicCd == 0 && UseRelicNow(f, h, crowd))
            {
                wantRelic = true;
                return input;
            }
            if (chargeFor > 0)
            {
                chargeFor--;
                input.Red = chargeFor > 0;
                return input;
            }
            if (crowd >= 3 && h.Swing == 0 && r.NextDouble() < 0.02)
            {
                chargeFor = Field.ChargeTicks + 4;
                input.Red = true;
                return input;
            }
            var boss = target.Kind == FoeKind.Bell;
            var reach = h.Reach + target.Radius - 1;
            var sight = f.Clear(h.X, h.Y, target.X, target.Y);
            var keepBack = boss && (target.Act == 1 || target.Act == 3);
            if (keepBack && best < 18)
            {
                (input.Dx, input.Dy) = Stick(h.X - target.X, h.Y - target.Y);
                return input;
            }
            if (best > reach && (best > 20 || target.Kind == FoeKind.Bone) && h.Ammo > 0 && sight && best < 52)
            {
                Go(target.X, target.Y);
                input.Green = tick % 2 == 0 || h.ShotCd > 0;
                return input;
            }
            if (best > reach - 1) Go(target.X, target.Y);
            else
            {
                (input.Dx, input.Dy) = Stick(target.X - h.X, target.Y - h.Y);
                if (h.Swing > 0) input.Dx = input.Dy = 0;
            }
            if (best < reach + 2) Swing(ref input);
            return input;
        }

        // ---------- Loot and the way on ----------
        Watch(f, h);
        if (errandsOff > 0 && f.Flow is { } way)
        {
            FollowFlow(f, h, way, ref input);
            return input;
        }
        var mine = f.Drops.Where(d => (d.Kind == DropKind.Item && d.Seat == id) || (d.Kind == DropKind.Heal && h.Hp < h.MaxHp * 0.7f) || d.Kind == DropKind.Spark)
            .OrderBy(d => MathF.Abs(d.X - h.X) + MathF.Abs(d.Y - h.Y)).FirstOrDefault();
        if (mine != null && MathF.Abs(mine.X - h.X) + MathF.Abs(mine.Y - h.Y) < 50 && f.Clear(h.X, h.Y, mine.X, mine.Y)
            && (partner == null || partner.Down || (MathF.Abs(mine.X - partner.X) < Field.LeashX - 4 && MathF.Abs(mine.Y - partner.Y) < Field.LeashY - 4)))
        {
            Go(mine.X, mine.Y);
            return input;
        }
        foreach (var p in f.Map.Props)
            if (!p.Broken && p.Kind != PropKind.Chest && MathF.Abs(p.X - h.X) < 7 && MathF.Abs(p.Y - h.Y) < 7 && r.NextDouble() < 0.3)
            {
                (input.Dx, input.Dy) = Stick(p.X - h.X, p.Y - h.Y);
                Swing(ref input);
                return input;
            }
        if (partner != null)
        {
            // Wait for a partner who has fallen behind.
            var flowP = f.Flow;
            if (flowP != null)
            {
                var me = flowP[(int)(h.Y / Map.T) * f.Map.W + (int)(h.X / Map.T)];
                var them = flowP[(int)(partner.Y / Map.T) * f.Map.W + (int)(partner.X / Map.T)];
                if (them != int.MaxValue && me < them - 10) { Go(partner.X, partner.Y); return input; }
            }
        }
        // A chest nearby is worth the walk.
        chest ??= f.Map.Props.FirstOrDefault(p => p.Kind == PropKind.Chest);
        if (chest != null && !chest.Broken && f.Current == null)
        {
            chestFlow ??= f.Map.Flow((int)(chest.X / Map.T), (int)(chest.Y / Map.T));
            var here = chestFlow[(int)(h.Y / Map.T) * f.Map.W + (int)(h.X / Map.T)];
            if (here < 45)
            {
                FollowFlow(f, h, chestFlow, ref input);
                return input;
            }
        }
        var flowN = f.Flow;
        if (flowN != null) FollowFlow(f, h, flowN, ref input);
        return input;
    }

    private bool UseRelicNow(Field f, Hero h, int crowd) => h.Profile.Relic.Type switch
    {
        ItemType.Mender => h.Hp < h.MaxHp * 0.45f || (f.Partner(h) is { Down: false } p && p.Hp < p.MaxHp * 0.4f),
        ItemType.Wisp => crowd >= 2 || f.Boss != null,
        _ => crowd >= 3 || (f.Boss != null && MathF.Abs(f.Boss.X - h.X) < 20 && MathF.Abs(f.Boss.Y - h.Y) < 20),
    };

    private void Swing(ref HeroInput input)
    {
        redTap = !redTap;
        input.Red = redTap;
    }

    // Progress watch: when the way on stops getting shorter outside a fight, drop the side errands a while.
    private int[]? goFlow;
    private (int, int) goAt;
    private int bestFlow = int.MaxValue, sinceBetter, errandsOff;
    private Room? watchRoom;

    private void Watch(Field f, Hero h)
    {
        if (errandsOff > 0) errandsOff--;
        var flow = f.Flow;
        if (flow == null || f.Current != null) { sinceBetter = 0; bestFlow = int.MaxValue; return; }
        if (f.NextRoom != watchRoom) { watchRoom = f.NextRoom; bestFlow = int.MaxValue; sinceBetter = 0; }
        var here = flow[(int)(h.Y / Map.T) * f.Map.W + (int)(h.X / Map.T)];
        if (here < bestFlow) { bestFlow = here; sinceBetter = 0; }
        else if (++sinceBetter > 240) { errandsOff = 180; sinceBetter = 0; bestFlow = int.MaxValue; }
    }

    private static void FollowFlow(Field f, Hero h, int[] flow, ref HeroInput input)
    {
        var m = f.Map;
        int tx = (int)(h.X / Map.T), ty = (int)(h.Y / Map.T);
        var here = flow[ty * m.W + tx];
        int bx = 0, by = 0;
        var best = here;
        for (var dy = -1; dy <= 1; dy++)
        for (var dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dy == 0) continue;
            int nx = tx + dx, ny = ty + dy;
            if (nx < 0 || ny < 0 || nx >= m.W || ny >= m.H) continue;
            var v = flow[ny * m.W + nx];
            if (dx != 0 && dy != 0 && (m.Solid(tx + dx, ty) || m.Solid(tx, ty + dy))) continue;
            if (v < best) { best = v; bx = dx; by = dy; }
        }
        if (bx == 0 && by == 0) return;
        // Steer for the middle of the next tile, so corners don't catch.
        float gx = (tx + bx) * Map.T + 2, gy = (ty + by) * Map.T + 2;
        (input.Dx, input.Dy) = Stick(gx - h.X, gy - h.Y);
    }

    // ---------- Camp ----------

    /// <summary>One frame of camp: move the cursor, act on an item, set the tier, then ready up.</summary>
    public HeroInput Camp(CampView v)
    {
        tick++;
        var input = new HeroInput();
        if (v.Ready) return input;
        if (++campWait < 20) return input;
        var beat = tick % 4 == 0;
        var p = v.Profile;
        var (want, act) = Plan(p);
        if (want < 0)
        {
            if (v.CanTier && v.Tier < v.MaxTier) { input.Dy = beat ? -1 : 0; return input; }
            input.Green = beat;
            return input;
        }
        if (v.Cursor != want)
        {
            input.Dx = beat ? (want > v.Cursor ? 1 : -1) : 0;
            return input;
        }
        if (act == 'R') input.Red = beat;
        else input.Blue = tick % 50 != 0;
        return input;
    }

    /// <summary>The next camp job: an entry (0-3 worn, 4+ pack) and a button, or -1 when done.</summary>
    private static (int, char) Plan(Profile p)
    {
        for (var i = 0; i < p.Pack.Count; i++)
        {
            var item = p.Pack[i];
            if (item.Worth > p.Worn(item.Slot).Worth + 0.4f) return (4 + i, 'R');
        }
        if (p.Pack.Count > 3)
        {
            var worst = p.Pack.Select((it, i) => (it, i)).OrderBy(x => x.it.Worth).First();
            return (4 + worst.i, 'B');
        }
        var slots = Enumerable.Range(0, 4).Select(i => (i, item: p.Worn((Slot)i))).OrderBy(x => x.item.Power).ThenBy(x => x.i);
        foreach (var (i, item) in slots)
            if (p.Sparks >= Gear.EnchantCost(item)) return (i, 'R');
        return (-1, ' ');
    }
}
