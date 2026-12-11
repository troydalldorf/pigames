namespace Crossdeck.Bits;

/// <summary>
/// Plays one seat by tapping its stick and buttons, one tap every few ticks, so a person can follow
/// what it does. It's the partner in 1P and plays both seats in the sim. Skill 1 plays sensibly
/// (blocks what's coming, covers its partner, marks for it, focuses fire); skill 0 plays any card it
/// can afford at any target. As the far seat it lets the near seat choose on the map and goes along.
/// </summary>
public sealed class Bot
{
    public readonly int Seat;
    public int Skill;
    public int Pace;
    private readonly Random r;
    private int wait;
    private (CardRef Card, int Idx, Monster? Target)? plan;

    private static readonly string[][] Rank =
    {
        new[] { "inferno", "wildfire", "heatwave", "blaze", "spark", "combust", "flick", "cinders", "stoke", "mark", "backdraft", "flurry", "firewall", "kindle" },
        new[] { "bastion", "shieldwall", "pincer", "shove", "anchor", "bulwark", "rally", "rouse", "cover", "spikes", "guard", "taunt", "bash", "relay" },
    };

    public Bot(int seat, int skill = 1, int seed = 1, int pace = 10)
    {
        Seat = seat;
        Skill = skill;
        Pace = pace;
        r = new Random(seed);
    }

    public void Think(Run run, SeatInput inp)
    {
        if (wait > 0)
        {
            wait--;
            return;
        }
        if (Tap(run, inp)) wait = Pace + r.Next(Pace / 2 + 1);
    }

    private int RankOf(string id)
    {
        var i = Array.IndexOf(Rank[Seat], id);
        return i < 0 ? 99 : i;
    }

    private bool Tap(Run run, SeatInput i)
    {
        var u = run.Ui[Seat];
        var h = run.Heroes[Seat];
        switch (run.Phase)
        {
            case RPhase.FloorIntro:
            case RPhase.EventResult:
                if (run.PhaseTicks > 60) { i.Green = true; return true; }
                return false;
            case RPhase.CharmGet:
                if (run.PhaseTicks > 90 && !u.Done) { i.Green = true; return true; }
                return false;
            case RPhase.Map: return MapTap(run, u, i);
            case RPhase.Fight: return FightTap(run, u, h, i);
            case RPhase.Reward:
                if (u.Done || run.PhaseTicks < 30) return false;
                var best = Enumerable.Range(0, u.Offer.Count).OrderBy(k => Skill == 0 ? r.Next(9) : RankOf(u.Offer[k])).First();
                if (Skill > 0 && h.Deck.Count >= 18 && RankOf(u.Offer[best]) > 5) { i.Blue = true; return true; }
                return Steer(u.Cursor, best, u.Offer.Count, i) || Press(i);
            case RPhase.Rest:
                if (u.Done || run.PhaseTicks < 30) return false;
                if (u.Sub == 1)
                {
                    var list = run.PickList(Seat);
                    var want = list.Select((d, k) => (k, rank: RankOf(h.Deck[d].Id))).OrderBy(o => o.rank).First().k;
                    return Steer(u.Pick, want, list.Count, i) || Press(i);
                }
                var heal = h.Hp < h.MaxHp * 6 / 10 || run.PickList(Seat).Count == 0;
                return Steer(u.Cursor, heal ? 0 : 1, 2, i) || Press(i);
            case RPhase.Shop: return ShopTap(run, u, h, i);
            case RPhase.Event:
                if (u.Done || run.PhaseTicks < 40) return false;
                var pick = run.Event!.Id switch
                {
                    "well" => run.Gold >= 50 ? 0 : 1,
                    "shrine" => h.Hp < h.MaxHp * 7 / 10 ? 0 : 1,
                    "peddler" => h.Hp > 32 ? 0 : 1,
                    _ => 0,
                };
                return Steer(u.Cursor, pick, 2, i) || Press(i);
        }
        return false;
    }

    private static bool Press(SeatInput i)
    {
        i.Green = true;
        return true;
    }

    /// <summary>Taps left or right (the short way round) until the cursor is on the wanted slot.</summary>
    private static bool Steer(int at, int want, int n, SeatInput i)
    {
        if (at == want || n <= 1) return false;
        var right = (want - at + n) % n;
        if (right <= n - right) i.Right = true; else i.Left = true;
        return true;
    }

    // ---------- Map ----------

    private bool MapTap(Run run, SeatUi u, SeatInput i)
    {
        var opts = run.Options();
        if (opts.Count == 0 || run.PhaseTicks < 30) return false;
        var other = run.Ui[1 - Seat];
        int want;
        if (Seat == 1 && other.Vote >= 0) want = other.Vote;
        else if (Seat == 1) return false;
        else want = BestRoom(run, opts);
        if (u.Vote == want) return false;
        if (u.Cursor != want)
        {
            // The map isn't turned for the far seat, so its stick works upside down here.
            var dec = u.Cursor > want;
            if (Seat == 0) { if (dec) i.Up = true; else i.Down = true; }
            else { if (dec) i.Down = true; else i.Up = true; }
            return true;
        }
        return Press(i);
    }

    private int BestRoom(Run run, List<Node> opts)
    {
        var hp = run.Heroes.Average(h => h.Down ? 0 : h.Hp / (double)h.MaxHp);
        double Score(Node n) => Skill == 0 ? r.NextDouble() : n.Room switch
        {
            Room.Rest => hp < 0.55 ? 3 : 0.4,
            Room.Elite => hp > 0.75 ? 2.4 : 0.1,
            Room.Shop => run.Gold >= 90 ? 2.2 : 0.5,
            Room.Event => 1.2,
            Room.Fight => hp > 0.4 ? 1.6 : 0.8,
            _ => 1,
        } + r.NextDouble() * 0.5;
        return opts.Select((n, k) => (k, s: Score(n))).OrderByDescending(o => o.s).First().k;
    }

    // ---------- Shop ----------

    private bool ShopTap(Run run, SeatUi u, Hero h, SeatInput i)
    {
        if (u.Done || run.PhaseTicks < 30) return false;
        if (u.Sub == 1)
        {
            var list = run.PickList(Seat);
            var want = list.Select((d, k) => (k, rank: h.Deck[d].Id is "jab" or "brace" ? -1 : RankOf(h.Deck[d].Id) + 50)).OrderBy(o => o.rank).First().k;
            return Steer(u.Pick, want, list.Count, i) || Press(i);
        }
        int slot = -1;
        if (Skill > 0)
        {
            if (Seat == 0 && run.ShopCharm != null && run.Gold >= Run.CharmPrice) slot = 3;
            else if (h.Hp < h.MaxHp / 2 && !u.HealBought && run.Gold >= Run.HealPrice) slot = 4;
            else
            {
                for (var k = 0; k < 3; k++)
                    if (!u.Sold[k] && run.Gold >= u.Price[k] + 20 && RankOf(u.Offer[k]) < 7 && (slot < 0 || RankOf(u.Offer[k]) < RankOf(u.Offer[slot])))
                        slot = k;
                if (slot < 0 && !u.RemoveBought && run.Gold >= Run.RemovePrice + 40 && h.Deck.Count > 12) slot = 5;
            }
        }
        if (slot < 0)
        {
            i.Blue = true;
            return true;
        }
        return Steer(u.Cursor, slot, Run.ShopSlots, i) || Press(i);
    }

    // ---------- Fights ----------

    private bool FightTap(Run run, SeatUi u, Hero h, SeatInput i)
    {
        var f = run.Fight!;
        if (f.Phase != FPhase.Plan || h.Ready || h.Down)
        {
            plan = null;
            return false;
        }
        if (f.PhaseTicks < 24) return false;
        if (plan is { } p && (p.Idx >= h.Hand.Count || h.Hand[p.Idx] != p.Card || (p.Target is { Dead: true }) || !f.CanPlay(Seat, p.Idx, p.Target)))
            plan = null;
        plan ??= Choose(f, h);
        if (plan is not { } pl)
        {
            i.Blue = true;
            return true;
        }
        if (Steer(u.Cursor, pl.Idx, h.Hand.Count, i)) return true;
        if (pl.Card.Def.Aim == Aim.Enemy && pl.Target != null)
        {
            var targets = f.Targets(Seat);
            var want = targets.IndexOf(pl.Target);
            if (want >= 0 && u.Target != want)
            {
                i.Up = true;
                return true;
            }
        }
        plan = null;
        return Press(i);
    }

    private int Incoming(Fight f, int seat)
    {
        var s = 0;
        foreach (var m in f.Living)
        {
            if (m.Next is not { Act: Act.Attack } n) continue;
            var t = f.TargetOf(m);
            if (t == seat || t == -1) s += Fight.HitOf(m) * n.Hits;
        }
        return s;
    }

    private (CardRef, int, Monster?)? Choose(Fight f, Hero h)
    {
        var es = f.Living.ToList();
        if (es.Count == 0) return null;
        var p = f.Partner(Seat);
        var opts = h.Hand.Select((c, k) => (c, k)).Where(o => f.CanPlay(Seat, o.k, es[0])).ToList();
        if (opts.Count == 0) return null;

        if (Skill == 0)
        {
            if (r.Next(5) == 0) return null;
            var o = opts[r.Next(opts.Count)];
            return (o.c, o.k, es[r.Next(es.Count)]);
        }

        var need = Incoming(f, Seat) - h.Block;
        var pneed = p.Down ? 0 : Incoming(f, p.Seat) - p.Block;
        var marked = es.FirstOrDefault(m => m.Mark == Seat);
        var low = es.OrderBy(m => m.Hp + m.Block).First();
        var high = es.OrderByDescending(m => m.Hp).First();
        var burning = es.OrderByDescending(m => m.Burn).First();
        var focus = marked ?? low;
        var pUp = !p.Down;
        (CardRef, int, Monster?)? Has(Monster? t, params string[] ids)
        {
            foreach (var id in ids)
                foreach (var o in opts)
                    if (o.c.Id == id) return (o.c, o.k, o.c.Def.Aim == Aim.Enemy ? t ?? focus : t);
            return null;
        }

        var pAtk = p.Hand.Any(c => c.Def.Kind == Kind.Attack && c.Cost <= p.Energy);

        return (h.Hand.Count > 1 && pUp && !p.Ready && p.Hand.Count < Fight.MaxHand ? Has(null, "relay") : null)
            ?? (p.Down ? Has(null, "rally") : null)
            ?? (pneed > 8 && p.Hp < 22 && f.Taunt < 0 && pUp ? Has(null, "taunt") : null)
            ?? (pneed > 2 && pUp ? Has(null, pneed > 9 ? "shieldwall" : "cover", "cover", "shieldwall") : null)
            ?? (need > 2 && pneed > 2 ? Has(null, "bastion", "firewall") : null)
            ?? (need > 7 ? Has(null, "bulwark", "anchor", "shove") : null)
            ?? (need > 2 ? Has(focus, "anchor", "brace", "shove", "guard", "bulwark", "firewall", "bastion") : null)
            ?? (need > 0 && h.Spikes == 0 ? Has(null, "spikes") : null)
            ?? (pUp && !p.Ready && pAtk && es.All(m => m.Mark != p.Seat) ? Has(high, "mark") : null)
            ?? (pUp && !p.Ready && p.Hand.Any(c => c.Cost > p.Energy) ? Has(null, "spark") : null)
            ?? (pUp && !p.Ready && p.Hand.Count < 4 ? Has(null, "rouse") : null)
            ?? (h.Block >= 6 ? Has(focus, "bash") : null)
            ?? (burning.Burn >= 3 ? Has(burning, "stoke", "backdraft") : null)
            ?? (high.Burn < 3 && high.Hp > 12 ? Has(high, "kindle") : null)
            ?? (es.Count > 1 ? Has(null, "wildfire", "cinders", "heatwave") : null)
            ?? Has(focus, "combust", "inferno", "pincer", "blaze", "shove", "flurry", "jab", "flick", "heatwave", "cinders", "wildfire")
            ?? (need > 0 ? Has(null, "brace", "guard", "anchor", "bulwark", "taunt") : null)
            ?? Has(null, "guard", "brace");
    }
}
