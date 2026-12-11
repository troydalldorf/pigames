namespace Crossdeck.Bits;

/// <summary>Things that happened during a tick, for the view's effects and the game's sounds.</summary>
public enum EvKind
{
    Play, NoPlay, HitMon, HitHero, Blocked, GainBlock, Burn, BurnTick, Kill, Down, Revive, Heal, Relay, Draw,
    Ready, Unready, Mark, Summon, Buff, Weaken, Melt, Energy, Spikes, MonBlock, MonHeal, Phase2, TurnStart,
    MonsterTurn, Won, Lost,
    Cursor, Error, Vote, Unvote, TieBreak, Travel, Enter, Pick, Skip, Buy, Charm, Upgrade, RestHeal, Floor, Choose, Inspect,
}

public sealed class Ev
{
    public EvKind Kind;
    public int Seat = -1;
    public int V;
    public Monster? Mon;
    public string? Card;
    public string? Tag;
    public int HandIdx = -1, HandCount;

    public override string ToString() => $"{Kind} seat{Seat} v{V} {Mon?.Def.Id} {Card} {Tag}";
}

/// <summary>A hero: kept for the whole run (HP, deck), with the state of the current fight on top.</summary>
public sealed class Hero
{
    public readonly int Seat;
    public HeroKind Kind => (HeroKind)Seat;
    public int Hp, MaxHp = 40;
    public bool Down;
    public readonly List<CardRef> Deck = new();

    // The current fight.
    public readonly List<CardRef> Draw = new(), Hand = new(), Discard = new();
    public int Block, Energy, Weak, Spikes;
    public bool KeepBlock, Ready, PlayedOne;

    public Hero(int seat)
    {
        Seat = seat;
        Hp = MaxHp;
        foreach (var id in Cards.Starter[seat]) Deck.Add(new CardRef(id));
    }

    public string Name => Cards.HeroName[Seat];
}

public sealed class Monster
{
    private static int nextId;
    public readonly int Id = ++nextId;
    public readonly MonsterDef Def;
    public int Hp, Max, Block, Burn, Strength, Step, X, Slot;
    public int Mark = -1;
    public bool Second;
    public Move? Next;
    public int ChosenTarget;

    public Monster(MonsterDef def, int x, int slot)
    {
        Def = def;
        Hp = Max = (int)MathF.Round(def.Hp * Monsters.HpScale);
        X = x;
        Slot = slot;
    }

    public bool Dead => Hp <= 0;
    public int W => Def.W;
    public int Cx => X + W / 2;
    public Move[] Pattern => Second && Def.Phase2 != null ? Def.Phase2 : Def.Pattern;
}

public enum FPhase { Plan, Monsters, Won, Lost }

/// <summary>
/// One fight's rules. Both seats plan at once: cards resolve as soon as they're played, and the
/// monsters act when both heroes are ready (or down). Monsters show their next move all through
/// planning. Seeded and deterministic; draws nothing. Monster turns are paced in ticks so the view
/// and sounds can follow them.
/// </summary>
public sealed class Fight
{
    public const int MaxHand = 6;
    public const int HandSize = 5;
    private const int CrossBit = 4;

    public readonly Hero[] H;
    public readonly List<Monster> Mons = new();
    public readonly bool Elite, Boss;
    public FPhase Phase { get; private set; } = FPhase.Plan;
    public int Turn { get; private set; }
    public int Taunt { get; private set; } = -1;
    public int PhaseTicks { get; private set; }

    private readonly Random rnd;
    private readonly HashSet<string> charms;
    private readonly Dictionary<Monster, int> hitBy = new();
    private readonly List<(int At, Action<List<Ev>> Do)> queue = new();
    private int clock;
    private readonly int[] slotX;

    public Fight(Hero[] heroes, string[] monsters, Random rnd, HashSet<string> charms, bool elite, bool boss, List<Ev> ev)
    {
        H = heroes;
        this.rnd = rnd;
        this.charms = charms;
        Elite = elite;
        Boss = boss;
        var defs = monsters.Select(Monsters.Get).ToArray();
        if (boss)
        {
            slotX = new[] { 2, 24, 52 };
            Mons.Add(new Monster(defs[0], 24, 1));
        }
        else
        {
            slotX = defs.Length switch { 1 => new[] { 27 }, 2 => new[] { 15, 39 }, _ => new[] { 6, 27, 48 } };
            for (var i = 0; i < defs.Length; i++) Mons.Add(new Monster(defs[i], slotX[i], i));
        }
        foreach (var m in Mons) m.Step = m.Def.Boss ? 0 : rnd.Next(m.Def.Pattern.Length);
        foreach (var h in H)
        {
            h.Draw.Clear();
            h.Hand.Clear();
            h.Discard.Clear();
            h.Draw.AddRange(h.Deck.OrderBy(_ => rnd.Next()));
            h.Block = h.Weak = h.Spikes = 0;
            h.KeepBlock = false;
        }
        if (charms.Contains("lantern"))
            foreach (var m in Mons) m.Burn += 3;
        StartTurn(ev);
    }

    public IEnumerable<Monster> Living => Mons.Where(m => !m.Dead);
    public bool Over => Phase is FPhase.Won or FPhase.Lost;
    public Hero Partner(int seat) => H[1 - seat];

    /// <summary>The living monsters in the order a seat cycles through them: left to right as that seat sees the table.</summary>
    public List<Monster> Targets(int seat)
    {
        var l = Living.OrderBy(m => m.X).ToList();
        if (seat == 1) l.Reverse();
        return l;
    }

    // ---------- Turns ----------

    private void StartTurn(List<Ev> ev)
    {
        Turn++;
        Taunt = -1;
        hitBy.Clear();
        foreach (var h in H)
        {
            h.Discard.AddRange(h.Hand);
            h.Hand.Clear();
            if (!h.KeepBlock) h.Block = 0;
            h.KeepBlock = false;
            h.Spikes = 0;
            h.PlayedOne = false;
            if (h.Down)
            {
                h.Ready = true;
                h.Energy = 0;
                continue;
            }
            h.Ready = false;
            h.Energy = 3 + (Turn == 1 && charms.Contains("plug") ? 1 : 0);
            DrawCards(h, Turn == 1 && charms.Contains("satchel") ? 6 : HandSize, ev, false);
        }
        foreach (var m in Living) ChooseMove(m);
        Phase = FPhase.Plan;
        PhaseTicks = 0;
        ev.Add(new Ev { Kind = EvKind.TurnStart, V = Turn });
    }

    private void ChooseMove(Monster m)
    {
        var p = m.Pattern;
        m.Next = p[m.Step % p.Length];
        var up = H.Where(h => !h.Down).ToArray();
        m.ChosenTarget = up.Length == 0 ? 0 : up[rnd.Next(up.Length)].Seat;
    }

    /// <summary>Which seat a monster's move is aimed at now: -1 for both. Taunt and Least-block aiming are live.</summary>
    public int TargetOf(Monster m)
    {
        if (m.Next == null) return 0;
        if (m.Next.Act is not (Act.Attack or Act.Weaken)) return -2;
        if (m.Next.Both) return -1;
        if (Taunt >= 0 && !H[Taunt].Down) return Taunt;
        if (H[0].Down) return 1;
        if (H[1].Down) return 0;
        if (m.Def.Aim == Aiming.LeastBlock) return H[0].Block < H[1].Block ? 0 : H[1].Block < H[0].Block ? 1 : m.ChosenTarget;
        return m.ChosenTarget;
    }

    /// <summary>Damage a monster's attack would do per hit now, before block.</summary>
    public static int HitOf(Monster m) => m.Next is { Act: Act.Attack } n ? (int)MathF.Round(n.V * Monsters.DmgScale) + m.Strength : 0;

    public void DrawCards(Hero h, int n, List<Ev> ev, bool announce = true)
    {
        var got = 0;
        for (var i = 0; i < n && h.Hand.Count < MaxHand; i++)
        {
            if (h.Draw.Count == 0)
            {
                if (h.Discard.Count == 0) break;
                h.Draw.AddRange(h.Discard.OrderBy(_ => rnd.Next()));
                h.Discard.Clear();
            }
            h.Hand.Add(h.Draw[^1]);
            h.Draw.RemoveAt(h.Draw.Count - 1);
            got++;
        }
        if (announce && got > 0) ev.Add(new Ev { Kind = EvKind.Draw, Seat = h.Seat, V = got });
    }

    public void SetReady(int seat, bool ready, List<Ev> ev)
    {
        var h = H[seat];
        if (Phase != FPhase.Plan || h.Down || h.Ready == ready) return;
        h.Ready = ready;
        ev.Add(new Ev { Kind = ready ? EvKind.Ready : EvKind.Unready, Seat = seat });
    }

    /// <summary>What a card would cost a hero right now (the Twin coin makes each hero's first card free).</summary>
    public int CostOf(Hero h, CardRef c) => charms.Contains("coin") && !h.PlayedOne ? 0 : c.Cost;

    /// <summary>Whether a hero can play the card at a hand position, aimed at a monster (for enemy cards).</summary>
    public bool CanPlay(int seat, int idx, Monster? target)
    {
        var h = H[seat];
        if (Phase != FPhase.Plan || h.Ready || h.Down || idx < 0 || idx >= h.Hand.Count) return false;
        var c = h.Hand[idx];
        if (CostOf(h, c) > h.Energy) return false;
        var p = Partner(seat);
        return c.Def.Aim switch
        {
            Aim.Enemy => target is { Dead: false },
            Aim.Ally => c.Id == "rally" || !p.Down,
            _ => true,
        };
    }

    public bool Play(int seat, int idx, Monster? target, List<Ev> ev)
    {
        if (!CanPlay(seat, idx, target))
        {
            ev.Add(new Ev { Kind = EvKind.NoPlay, Seat = seat });
            return false;
        }
        var h = H[seat];
        var p = Partner(seat);
        var c = h.Hand[idx];
        h.Energy -= CostOf(h, c);
        h.PlayedOne = true;
        var count = h.Hand.Count;
        h.Hand.RemoveAt(idx);
        h.Discard.Add(c);
        ev.Add(new Ev { Kind = EvKind.Play, Seat = seat, Card = c.Id, Mon = target, HandIdx = idx, HandCount = count, V = c.Value });
        var v = c.Value;
        var t = target!;
        switch (c.Id)
        {
            case "jab": Hit(seat, t, v + (charms.Contains("whetstone") ? 3 : 0), ev); break;
            case "flurry": for (var i = 0; i < 3; i++) Hit(seat, t, v, ev); break;
            case "inferno": Hit(seat, t, v, ev); break;
            case "flick": Hit(seat, t, v, ev); DrawCards(h, 1, ev); break;
            case "blaze": Hit(seat, t, v + (t.Burn > 0 ? 4 : 0), ev); break;
            case "combust": Hit(seat, t, v, ev); HurtSelf(h, 3, ev); break;
            case "backdraft": Hit(seat, t, t.Burn * 2, ev); break;
            case "bash": Hit(seat, t, h.Block, ev); break;
            case "shove": Hit(seat, t, v, ev); GainBlock(h, v, ev); break;
            case "pincer":
                var allyHit = hitBy.TryGetValue(t, out var mask) && (mask & (1 << p.Seat)) != 0;
                Hit(seat, t, v, ev);
                if (allyHit) Hit(seat, t, v, ev);
                break;
            case "kindle": AddBurn(t, v, seat, ev); break;
            case "stoke": AddBurn(t, t.Burn, seat, ev); break;
            case "cinders":
            case "wildfire":
                foreach (var m in Living.ToList()) AddBurn(m, v, seat, ev);
                break;
            case "heatwave":
                foreach (var m in Living.ToList()) Hit(seat, m, v, ev);
                break;
            case "mark":
                t.Mark = p.Seat;
                ev.Add(new Ev { Kind = EvKind.Mark, Seat = seat, Mon = t });
                break;
            case "brace":
            case "bulwark":
            case "guard":
                GainBlock(h, v, ev);
                break;
            case "anchor":
                GainBlock(h, v, ev);
                h.KeepBlock = true;
                break;
            case "taunt":
                GainBlock(h, v, ev);
                Taunt = seat;
                break;
            case "spikes":
                h.Spikes += v;
                ev.Add(new Ev { Kind = EvKind.Spikes, Seat = seat, V = h.Spikes });
                break;
            case "cover":
            case "shieldwall":
                GainBlock(p, v, ev);
                break;
            case "firewall":
            case "bastion":
                GainBlock(h, v, ev);
                if (!p.Down) GainBlock(p, v, ev);
                break;
            case "spark":
                p.Energy += v;
                ev.Add(new Ev { Kind = EvKind.Energy, Seat = p.Seat, V = v });
                break;
            case "rouse":
                DrawCards(p, v, ev);
                break;
            case "rally":
                if (p.Down) Revive(p, v, ev);
                else
                {
                    p.Hp = Math.Min(p.MaxHp, p.Hp + v);
                    ev.Add(new Ev { Kind = EvKind.Heal, Seat = p.Seat, V = v });
                }
                break;
            case "relay":
                if (h.Hand.Count > 0)
                {
                    var j = Math.Min(idx, h.Hand.Count - 1);
                    var g = h.Hand[j];
                    h.Hand.RemoveAt(j);
                    if (p.Hand.Count < MaxHand && !p.Down) p.Hand.Add(g); else p.Discard.Add(g);
                    ev.Add(new Ev { Kind = EvKind.Relay, Seat = seat, Card = g.Id, HandIdx = j, HandCount = h.Hand.Count + 1 });
                }
                DrawCards(h, v, ev);
                break;
        }
        CheckWon(ev);
        return true;
    }

    private void Revive(Hero h, int hp, List<Ev> ev)
    {
        h.Down = false;
        h.Hp = hp;
        if (Phase == FPhase.Plan)
        {
            h.Ready = false;
            h.Energy = 1;
            DrawCards(h, 3, ev, false);
        }
        ev.Add(new Ev { Kind = EvKind.Revive, Seat = h.Seat, V = hp });
    }

    private void HurtSelf(Hero h, int v, List<Ev> ev)
    {
        h.Hp = Math.Max(1, h.Hp - v);
        ev.Add(new Ev { Kind = EvKind.HitHero, Seat = h.Seat, V = v, Tag = "SELF" });
    }

    private void GainBlock(Hero h, int v, List<Ev> ev, bool tether = true)
    {
        h.Block += v;
        ev.Add(new Ev { Kind = EvKind.GainBlock, Seat = h.Seat, V = v });
        var p = Partner(h.Seat);
        if (tether && charms.Contains("tether") && !p.Down) GainBlock(p, 2, ev, false);
    }

    private void AddBurn(Monster m, int v, int seat, List<Ev> ev)
    {
        if (m.Dead || v <= 0) return;
        m.Burn += v;
        ev.Add(new Ev { Kind = EvKind.Burn, Seat = seat, Mon = m, V = v });
    }

    /// <summary>A hero's hit on a monster: Weak, Mark and Crossfire apply, then the monster's block.</summary>
    private void Hit(int seat, Monster m, int dmg, List<Ev> ev)
    {
        if (m.Dead) return;
        string? tag = null;
        if (H[seat].Weak > 0) dmg = dmg * 3 / 4;
        if (m.Mark == seat)
        {
            dmg *= 2;
            m.Mark = -1;
            tag = "X2";
        }
        hitBy.TryGetValue(m, out var mask);
        if ((mask & (1 << (1 - seat))) != 0 && (mask & CrossBit) == 0)
        {
            dmg += charms.Contains("bell") ? 6 : 3;
            mask |= CrossBit;
            tag ??= charms.Contains("bell") ? "+6" : "+3";
        }
        hitBy[m] = mask | (1 << seat);
        var soaked = Math.Min(m.Block, dmg);
        m.Block -= soaked;
        dmg -= soaked;
        m.Hp -= dmg;
        ev.Add(new Ev { Kind = EvKind.HitMon, Seat = seat, Mon = m, V = dmg, Tag = tag, HandIdx = soaked });
        if (m.Dead) Killed(m, seat, ev);
        else if (m.Def.Phase2 != null && !m.Second && m.Hp * 2 <= m.Max)
        {
            m.Second = true;
            m.Step = 0;
            if (Phase == FPhase.Plan) ChooseMove(m);
            ev.Add(new Ev { Kind = EvKind.Phase2, Mon = m });
        }
    }

    private void Killed(Monster m, int seat, List<Ev> ev)
    {
        m.Hp = 0;
        m.Burn = 0;
        m.Mark = -1;
        ev.Add(new Ev { Kind = EvKind.Kill, Seat = seat, Mon = m });
    }

    private void CheckWon(List<Ev> ev)
    {
        if (Over || Living.Any()) return;
        Phase = FPhase.Won;
        queue.Clear();
        foreach (var h in H)
        {
            h.Discard.AddRange(h.Hand);
            h.Hand.Clear();
            h.Block = 0;
        }
        ev.Add(new Ev { Kind = EvKind.Won });
    }

    // ---------- The monsters' turn ----------

    private void BeginMonsters(List<Ev> ev)
    {
        Phase = FPhase.Monsters;
        PhaseTicks = 0;
        foreach (var h in H)
        {
            if (h.Weak > 0) h.Weak--;
            h.Discard.AddRange(h.Hand);
            h.Hand.Clear();
        }
        ev.Add(new Ev { Kind = EvKind.MonsterTurn });
        queue.Clear();
        clock = 0;
        var t = 14;
        foreach (var m in Living.OrderBy(m => m.X).ToList())
        {
            if (m.Burn <= 0) continue;
            queue.Add((t, e => BurnTick(m, e)));
            t += 16;
        }
        foreach (var m in Living.OrderBy(m => m.X).ToList())
        {
            queue.Add((t, e => DoMove(m, e)));
            t += m.Next is { Hits: > 1 } n ? 26 + n.Hits * 6 : 30;
        }
        queue.Add((t + 16, e =>
        {
            if (H.All(h => h.Down))
            {
                Phase = FPhase.Lost;
                e.Add(new Ev { Kind = EvKind.Lost });
            }
            else StartTurn(e);
        }));
    }

    private void BurnTick(Monster m, List<Ev> ev)
    {
        if (m.Dead || m.Burn <= 0) return;
        m.Hp -= m.Burn;
        ev.Add(new Ev { Kind = EvKind.BurnTick, Mon = m, V = m.Burn });
        m.Burn--;
        if (m.Dead)
        {
            Killed(m, -1, ev);
            CheckWon(ev);
        }
    }

    private void DoMove(Monster m, List<Ev> ev)
    {
        if (m.Dead || Over || m.Next == null) return;
        var mv = m.Next;
        var target = TargetOf(m);
        m.Block = 0;
        switch (mv.Act)
        {
            case Bits.Act.Attack:
                for (var i = 0; i < mv.Hits; i++)
                {
                    if (target == -1) { HitHero(0, m, ev); HitHero(1, m, ev); }
                    else HitHero(target, m, ev);
                    if (m.Dead) break;
                }
                break;
            case Bits.Act.Block:
                m.Block = mv.V;
                ev.Add(new Ev { Kind = EvKind.MonBlock, Mon = m, V = mv.V });
                break;
            case Bits.Act.Buff:
                m.Strength += mv.V;
                ev.Add(new Ev { Kind = EvKind.Buff, Mon = m, V = mv.V });
                break;
            case Bits.Act.Weaken:
                foreach (var h in H)
                    if (!h.Down && (target == -1 || target == h.Seat))
                    {
                        h.Weak += mv.V;
                        ev.Add(new Ev { Kind = EvKind.Weaken, Seat = h.Seat, Mon = m, V = mv.V });
                    }
                break;
            case Bits.Act.Summon:
                Summon(m, ev);
                break;
            case Bits.Act.Heal:
                foreach (var o in Living)
                {
                    var before = o.Hp;
                    o.Hp = Math.Min(o.Max, o.Hp + mv.V);
                    if (o.Hp > before) ev.Add(new Ev { Kind = EvKind.MonHeal, Mon = o, V = o.Hp - before });
                }
                break;
            case Bits.Act.Melt:
                foreach (var h in H)
                {
                    h.Block = 0;
                    h.KeepBlock = false;
                }
                ev.Add(new Ev { Kind = EvKind.Melt, Mon = m });
                break;
        }
        m.Step++;
        m.Next = null;
    }

    private void Summon(Monster boss, List<Ev> ev)
    {
        if (boss.Def.Summons == null) return;
        foreach (var slot in new[] { 0, 2 })
        {
            if (Mons.Any(o => o.Slot == slot && !o.Dead)) continue;
            Mons.RemoveAll(o => o.Slot == slot);
            var m = new Monster(Monsters.Get(boss.Def.Summons), slotX[slot], slot);
            m.Step = rnd.Next(m.Def.Pattern.Length);
            Mons.Add(m);
            ev.Add(new Ev { Kind = EvKind.Summon, Mon = m });
            return;
        }
        // No room: the boss toughens up instead.
        boss.Block += 10;
        ev.Add(new Ev { Kind = EvKind.MonBlock, Mon = boss, V = 10 });
    }

    private void HitHero(int seat, Monster m, List<Ev> ev)
    {
        var h = H[seat];
        if (h.Down) return;
        var dmg = HitOf(m);
        var soaked = Math.Min(h.Block, dmg);
        h.Block -= soaked;
        dmg -= soaked;
        h.Hp -= dmg;
        ev.Add(new Ev { Kind = dmg > 0 ? EvKind.HitHero : EvKind.Blocked, Seat = seat, Mon = m, V = dmg, HandIdx = soaked });
        if (h.Spikes > 0 && !m.Dead)
        {
            m.Hp -= h.Spikes;
            ev.Add(new Ev { Kind = EvKind.HitMon, Seat = seat, Mon = m, V = h.Spikes, Tag = "SPIKE" });
            if (m.Dead)
            {
                Killed(m, seat, ev);
                CheckWon(ev);
            }
        }
        if (h.Hp <= 0)
        {
            h.Hp = 0;
            h.Down = true;
            h.Block = 0;
            h.Ready = true;
            h.Discard.AddRange(h.Hand);
            h.Hand.Clear();
            ev.Add(new Ev { Kind = EvKind.Down, Seat = seat });
        }
    }

    // ---------- Each tick ----------

    public void Step(List<Ev> ev)
    {
        PhaseTicks++;
        switch (Phase)
        {
            case FPhase.Plan:
                if (H.All(h => h.Ready || h.Down) && PhaseTicks > 10) BeginMonsters(ev);
                break;
            case FPhase.Monsters:
                clock++;
                while (queue.Count > 0 && queue[0].At <= clock && Phase == FPhase.Monsters)
                {
                    var q = queue[0];
                    queue.RemoveAt(0);
                    q.Do(ev);
                }
                break;
        }
    }
}
