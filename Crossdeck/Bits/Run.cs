namespace Crossdeck.Bits;

/// <summary>One seat's controller taps for a tick. Directions are as that seat sees the table.</summary>
public sealed class SeatInput
{
    public bool Left, Right, Up, Down, Green, Blue, Red;

    public void Clear() => Left = Right = Up = Down = Green = Blue = Red = false;
}

public enum Room { Fight, Elite, Rest, Shop, Event, Boss }

public sealed class Node
{
    public int Col, Y;
    public Room Room;
    public readonly List<int> Next = new();
}

/// <summary>
/// A floor's map: seven columns of rooms then the boss, left to right across the panel, so both
/// seats read it the same way. Rooms sit in five lanes; each links to the nearest one or two rooms
/// in the next column.
/// </summary>
public sealed class FloorMap
{
    public static readonly int[] Lanes = { 14, 23, 32, 41, 50 };
    public const int Columns = 8;
    public readonly List<List<Node>> Cols = new();

    public static int ColX(int c) => 4 + c * 8;

    public FloorMap(int seed)
    {
        var r = new Random(seed);
        for (var c = 0; c < Columns; c++)
        {
            var n = c == Columns - 1 ? 1 : c == Columns - 2 ? 2 : 2 + r.Next(2);
            var lanes = c == Columns - 1 ? new[] { 32 } : Lanes.OrderBy(_ => r.Next()).Take(n).OrderBy(y => y).ToArray();
            Cols.Add(lanes.Select(y => new Node { Col = c, Y = y, Room = RoomFor(c, r) }).ToList());
        }
        Cols[Columns - 2][0].Room = Room.Rest;
        Cols[Columns - 2][1].Room = r.Next(2) == 0 ? Room.Shop : Room.Rest;
        if (!Cols.Any(col => col.Any(n => n.Room == Room.Elite)))
            Cols[3 + r.Next(3)][0].Room = Room.Elite;
        if (!Cols.Take(Columns - 2).Any(col => col.Any(n => n.Room == Room.Shop)))
        {
            var col = Cols[2 + r.Next(3)];
            var nd = col.FirstOrDefault(n => n.Room != Room.Elite) ?? col[0];
            nd.Room = Room.Shop;
        }
        for (var c = 0; c < Columns - 1; c++)
        {
            var next = Cols[c + 1];
            foreach (var nd in Cols[c])
                foreach (var j in next.Select((m, j) => (j, d: Math.Abs(m.Y - nd.Y))).OrderBy(o => o.d).Take(Math.Min(2, next.Count)).Select(o => o.j))
                    nd.Next.Add(j);
            for (var j = 0; j < next.Count; j++)
                if (!Cols[c].Any(nd => nd.Next.Contains(j)))
                    Cols[c].OrderBy(nd => Math.Abs(nd.Y - next[j].Y)).First().Next.Add(j);
            foreach (var nd in Cols[c]) nd.Next.Sort();
        }
    }

    private static Room RoomFor(int c, Random r)
    {
        if (c == Columns - 1) return Room.Boss;
        if (c == 0) return Room.Fight;
        var roll = r.Next(100);
        if (roll < 45) return Room.Fight;
        if (roll < 67) return Room.Event;
        if (roll < 80) return c >= 2 ? Room.Elite : Room.Fight;
        if (roll < 90) return Room.Shop;
        return c >= 3 ? Room.Rest : Room.Event;
    }
}

public enum RPhase { Title, FloorIntro, Map, Travel, Fight, Clear, CharmGet, Reward, Rest, Shop, Event, EventResult, Won, Lost }

/// <summary>A seat's menu state on whichever screen is up.</summary>
public sealed class SeatUi
{
    public int Cursor, Target, Vote = -1, Sub, Pick;
    public bool Done, Inspect;
    public string Result = "";
    public readonly List<string> Offer = new();
    public readonly List<int> Price = new();
    public readonly List<bool> Sold = new();
    public bool HealBought, RemoveBought;

    public void Reset()
    {
        Cursor = Target = Sub = Pick = 0;
        Vote = -1;
        Done = Inspect = false;
        Result = "";
        Offer.Clear();
        Price.Clear();
        Sold.Clear();
        HealBought = RemoveBought = false;
    }
}

public sealed record EventDef(string Id, string Name, string[] Text, string[] Options);

/// <summary>What's kept between rooms, for continuing a run after the box is switched off.</summary>
public sealed class SaveData
{
    public int Seed { get; set; }
    public int Floor { get; set; }
    public int Col { get; set; }
    public int Node { get; set; }
    public List<int> Trail { get; set; } = new();
    public int Gold { get; set; }
    public List<string> Charms { get; set; } = new();
    public int Score { get; set; }
    public int TieTurn { get; set; }
    public int Rooms { get; set; }
    public List<int> Hp { get; set; } = new();
    public List<bool> Down { get; set; } = new();
    public List<List<string>> Decks { get; set; } = new();
}

/// <summary>
/// A whole run: three floors of rooms and a boss each. Both seats steer every screen at once:
/// they vote on the map, fight together, and each picks their own rewards, rest choice, shop buys
/// and event answer. Gold, charms and the map are shared; decks and HP are each hero's own.
/// Seeded and deterministic; draws nothing and touches no files.
/// </summary>
public sealed class Run
{
    public const int Floors = 3;
    public const int TieTicks = 150;
    public const int CharmPrice = 120, HealPrice = 30, HealAmount = 12, RemovePrice = 50;

    public readonly Hero[] Heroes = { new(0), new(1) };
    public readonly SeatUi[] Ui = { new(), new() };
    public readonly HashSet<string> Charms = new();
    public int Gold = 30, Floor, Col = -1, Node = -1, Score, TieTurn, Rooms, TieTimer;
    public readonly List<(int Col, int Node)> Trail = new();
    public FloorMap Map { get; private set; }
    public Fight? Fight { get; private set; }
    public RPhase Phase { get; private set; }
    public int PhaseTicks { get; private set; }
    public Room Current { get; private set; }
    public string? NewCharm { get; private set; }
    public string? ShopCharm { get; private set; }
    public EventDef? Event { get; private set; }
    public int Seed { get; private set; }
    public SaveData? Offered { get; private set; }

    /// <summary>Set when the run reaches the map between rooms; the game saves then clears it.</summary>
    public bool SaveDue;

    /// <summary>Set when a run is finished or abandoned, so the save should be deleted.</summary>
    public bool SaveDead;

    private Random rnd;
    private int floorSeed;

    public static readonly EventDef[] Events =
    {
        new("shrine", "SHRINE", new[] { "PRAY: +8 HP", "OFFER: -5 HP", "AND UPGRADE" }, new[] { "PRAY", "OFFER" }),
        new("well", "WELL", new[] { "TOSS 25 $", "BOTH TOSS:", "A CHARM" }, new[] { "TOSS", "LEAVE" }),
        new("peddler", "PEDDLER", new[] { "SELL 6 HP", "FOR 30 $" }, new[] { "SELL", "LEAVE" }),
        new("cache", "CACHE", new[] { "TAKE A", "RANDOM CARD" }, new[] { "TAKE", "LEAVE" }),
    };

    public Run(int seed, SaveData? offer = null)
    {
        Seed = seed;
        rnd = new Random(seed);
        Map = new FloorMap(seed * 7 + 1);
        if (offer != null)
        {
            Offered = offer;
            Phase = RPhase.Title;
        }
        else StartFloor(new List<Ev>());
    }

    public FloorDef FloorDef => Monsters.Floors[Floor];

    public List<Node> Options()
    {
        if (Col >= FloorMap.Columns - 1) return new List<Node>();
        if (Col < 0) return Map.Cols[0];
        return Map.Cols[Col][Node].Next.Select(j => Map.Cols[Col + 1][j]).ToList();
    }

    private void SetPhase(RPhase p)
    {
        Phase = p;
        PhaseTicks = 0;
        foreach (var u in Ui) u.Reset();
    }

    // ---------- Floors and the map ----------

    private void StartFloor(List<Ev> ev)
    {
        floorSeed = Seed * 31 + Floor * 977 + 5;
        Map = new FloorMap(floorSeed);
        Col = -1;
        Node = -1;
        Trail.Clear();
        SetPhase(RPhase.FloorIntro);
        ev.Add(new Ev { Kind = EvKind.Floor, V = Floor });
    }

    private void ToMap()
    {
        SetPhase(RPhase.Map);
        SaveDue = true;
    }

    private void Travel(int option, List<Ev> ev)
    {
        var opts = Options();
        var nd = opts[option];
        Col = nd.Col;
        Node = Map.Cols[Col].IndexOf(nd);
        Trail.Add((Col, Node));
        SetPhase(RPhase.Travel);
        ev.Add(new Ev { Kind = EvKind.Travel, V = (int)nd.Room });
    }

    private void Enter(List<Ev> ev)
    {
        var nd = Map.Cols[Col][Node];
        Current = nd.Room;
        Rooms++;
        ev.Add(new Ev { Kind = EvKind.Enter, V = (int)Current });
        switch (Current)
        {
            case Room.Fight:
            case Room.Elite:
            case Room.Boss:
                var f = FloorDef;
                var groups = Current == Room.Boss ? new[] { new[] { f.Boss } } : Current == Room.Elite ? f.Elites : Col <= 2 ? f.Easy : f.Hard;
                var group = groups[rnd.Next(groups.Length)];
                SetPhase(RPhase.Fight);
                Fight = new Fight(Heroes, group, rnd, Charms, Current == Room.Elite, Current == Room.Boss, ev);
                break;
            case Room.Rest:
                SetPhase(RPhase.Rest);
                foreach (var h in Heroes)
                    if (h.Down)
                    {
                        h.Down = false;
                        h.Hp = h.MaxHp * 3 / 10;
                        ev.Add(new Ev { Kind = EvKind.Revive, Seat = h.Seat, V = h.Hp });
                    }
                break;
            case Room.Shop:
                SetPhase(RPhase.Shop);
                ShopCharm = RandomCharm();
                for (var s = 0; s < 2; s++)
                {
                    var u = Ui[s];
                    foreach (var id in Cards.Pool[s].OrderBy(_ => rnd.Next()).Take(3))
                    {
                        u.Offer.Add(id);
                        u.Price.Add(40 + Cards.Get(id).Cost * 15 + rnd.Next(3) * 5);
                        u.Sold.Add(false);
                    }
                }
                break;
            case Room.Event:
                SetPhase(RPhase.Event);
                Event = Events[rnd.Next(Events.Length)];
                break;
        }
    }

    private string? RandomCharm()
    {
        var left = Bits.Charms.All.Where(c => !Charms.Contains(c.Id)).ToArray();
        return left.Length == 0 ? null : left[rnd.Next(left.Length)].Id;
    }

    private void OfferRewards()
    {
        SetPhase(RPhase.Reward);
        for (var s = 0; s < 2; s++)
            foreach (var id in Cards.Pool[s].OrderBy(_ => rnd.Next()).Take(3))
                Ui[s].Offer.Add(id);
    }

    private void AfterFight(List<Ev> ev)
    {
        var mult = Floor + 1;
        Score += (Current == Room.Boss ? 400 : Current == Room.Elite ? 120 : 40) * mult;
        Gold += Current == Room.Boss ? 60 : Current == Room.Elite ? 30 + rnd.Next(11) : 12 + rnd.Next(9);
        if (Charms.Contains("flask"))
            foreach (var h in Heroes.Where(h => !h.Down)) h.Hp = Math.Min(h.MaxHp, h.Hp + 4);
        if (Current == Room.Boss && Floor == Floors - 1)
        {
            Finish(true, ev);
            return;
        }
        if (Current is Room.Elite or Room.Boss && (NewCharm = RandomCharm()) != null)
        {
            Charms.Add(NewCharm);
            SetPhase(RPhase.CharmGet);
            ev.Add(new Ev { Kind = EvKind.Charm, Tag = NewCharm });
            return;
        }
        OfferRewards();
    }

    private void Finish(bool won, List<Ev> ev)
    {
        Score += Heroes.Sum(h => h.Hp) + Gold / 4 + (won ? 1000 : 0);
        Fight = null;
        SetPhase(won ? RPhase.Won : RPhase.Lost);
        SaveDead = true;
        ev.Add(new Ev { Kind = won ? EvKind.Won : EvKind.Lost, Tag = "RUN" });
    }

    private void AfterRewards(List<Ev> ev)
    {
        if (Current == Room.Boss)
        {
            foreach (var h in Heroes)
            {
                if (h.Down)
                {
                    h.Down = false;
                    h.Hp = h.MaxHp / 2;
                }
                else h.Hp = Math.Min(h.MaxHp, h.Hp + h.MaxHp / 4);
            }
            Floor++;
            StartFloor(ev);
            return;
        }
        ToMap();
    }

    // ---------- Each tick ----------

    public void Step(SeatInput[] inp, List<Ev> ev)
    {
        PhaseTicks++;
        switch (Phase)
        {
            case RPhase.Title: StepTitle(inp, ev); break;
            case RPhase.FloorIntro:
                if (PhaseTicks > 150 || (PhaseTicks > 30 && inp.Any(i => i.Green))) ToMap();
                break;
            case RPhase.Map: StepMap(inp, ev); break;
            case RPhase.Travel:
                if (PhaseTicks >= 36) Enter(ev);
                break;
            case RPhase.Fight: StepFight(inp, ev); break;
            case RPhase.Clear:
                if (PhaseTicks >= 80) AfterFight(ev);
                break;
            case RPhase.CharmGet:
                for (var s = 0; s < 2; s++) if (inp[s].Green && PhaseTicks > 40) Ui[s].Done = true;
                if (PhaseTicks > 300 || Ui.All(u => u.Done)) OfferRewards();
                break;
            case RPhase.Reward: StepReward(inp, ev); break;
            case RPhase.Rest: StepRest(inp, ev); break;
            case RPhase.Shop: StepShop(inp, ev); break;
            case RPhase.Event: StepEvent(inp, ev); break;
            case RPhase.EventResult:
                if (PhaseTicks > 150 || (PhaseTicks > 40 && inp.Any(i => i.Green))) ToMap();
                break;
        }
    }

    private void StepTitle(SeatInput[] inp, List<Ev> ev)
    {
        for (var s = 0; s < 2; s++)
        {
            var u = Ui[0];
            if (inp[s].Left || inp[s].Right || inp[s].Up || inp[s].Down)
            {
                u.Cursor = 1 - u.Cursor;
                ev.Add(new Ev { Kind = EvKind.Cursor, Seat = s });
            }
            if (!inp[s].Green || PhaseTicks < 10) continue;
            ev.Add(new Ev { Kind = EvKind.Choose, Seat = s, V = u.Cursor });
            if (u.Cursor == 0 && Offered != null) Restore(Offered);
            else
            {
                SaveDead = true;
                StartFloor(ev);
            }
            Offered = null;
            return;
        }
    }

    private void StepMap(SeatInput[] inp, List<Ev> ev)
    {
        var opts = Options();
        if (opts.Count == 0) return;
        for (var s = 0; s < 2; s++)
        {
            var u = Ui[s];
            var i = inp[s];
            // The map isn't turned for the far seat, so their up is the screen's down.
            var up = s == 0 ? i.Up : i.Down;
            var down = s == 0 ? i.Down : i.Up;
            if (up || down || i.Left || i.Right)
            {
                var d = up || (s == 0 ? i.Left : i.Right) ? -1 : 1;
                u.Cursor = Math.Clamp(u.Cursor + d, 0, opts.Count - 1);
                if (u.Vote >= 0) ev.Add(new Ev { Kind = EvKind.Unvote, Seat = s });
                u.Vote = -1;
                ev.Add(new Ev { Kind = EvKind.Cursor, Seat = s });
            }
            if (i.Green && u.Vote < 0)
            {
                u.Vote = u.Cursor;
                ev.Add(new Ev { Kind = EvKind.Vote, Seat = s, V = u.Cursor });
            }
            if (i.Blue && u.Vote >= 0)
            {
                u.Vote = -1;
                ev.Add(new Ev { Kind = EvKind.Unvote, Seat = s });
            }
            u.Cursor = Math.Clamp(u.Cursor, 0, opts.Count - 1);
        }
        int a = Ui[0].Vote, b = Ui[1].Vote;
        if (a >= 0 && a == b)
        {
            TieTimer = 0;
            Travel(a, ev);
        }
        else if (a >= 0 && b >= 0)
        {
            if (++TieTimer >= TieTicks)
            {
                var decider = TieTurn;
                TieTurn = 1 - TieTurn;
                TieTimer = 0;
                ev.Add(new Ev { Kind = EvKind.TieBreak, Seat = decider });
                Travel(Ui[decider].Vote, ev);
            }
        }
        else TieTimer = 0;
    }

    private void StepFight(SeatInput[] inp, List<Ev> ev)
    {
        var f = Fight!;
        for (var s = 0; s < 2; s++)
        {
            var u = Ui[s];
            var h = Heroes[s];
            var i = inp[s];
            var n = h.Hand.Count;
            if (i.Left || i.Right)
            {
                if (n > 0) u.Cursor = (u.Cursor + (i.Right ? 1 : -1) + n) % n;
                ev.Add(new Ev { Kind = EvKind.Cursor, Seat = s });
            }
            var targets = f.Targets(s);
            if ((i.Up || i.Down) && targets.Count > 0)
            {
                u.Target = (u.Target + (i.Up ? 1 : -1) + targets.Count) % targets.Count;
                ev.Add(new Ev { Kind = EvKind.Cursor, Seat = s, Tag = "TARGET" });
            }
            if (i.Red && n > 0)
            {
                u.Inspect = !u.Inspect;
                ev.Add(new Ev { Kind = EvKind.Inspect, Seat = s });
            }
            if (i.Green && f.Phase == FPhase.Plan)
            {
                if (h.Ready || n == 0) ev.Add(new Ev { Kind = EvKind.NoPlay, Seat = s });
                else
                {
                    targets = f.Targets(s);
                    var t = targets.Count > 0 ? targets[Math.Clamp(u.Target, 0, targets.Count - 1)] : null;
                    if (f.Play(s, Math.Clamp(u.Cursor, 0, n - 1), t, ev)) u.Inspect = false;
                }
            }
            if (i.Blue) f.SetReady(s, !h.Ready, ev);
            ClampFight(s);
        }
        f.Step(ev);
        for (var s = 0; s < 2; s++) ClampFight(s);
        if (f.Phase == FPhase.Won)
        {
            SetPhase(RPhase.Clear);
            foreach (var h in Heroes) h.Block = 0;
        }
        else if (f.Phase == FPhase.Lost) Finish(false, ev);
    }

    private void ClampFight(int s)
    {
        var u = Ui[s];
        var n = Heroes[s].Hand.Count;
        u.Cursor = n == 0 ? 0 : Math.Clamp(u.Cursor, 0, n - 1);
        var t = Fight!.Targets(s).Count;
        u.Target = t == 0 ? 0 : Math.Clamp(u.Target, 0, t - 1);
        if (n == 0) u.Inspect = false;
    }

    private void StepReward(SeatInput[] inp, List<Ev> ev)
    {
        for (var s = 0; s < 2; s++)
        {
            var u = Ui[s];
            var i = inp[s];
            if (u.Done) continue;
            if (i.Left || i.Right)
            {
                u.Cursor = (u.Cursor + (i.Right ? 1 : -1) + u.Offer.Count) % u.Offer.Count;
                ev.Add(new Ev { Kind = EvKind.Cursor, Seat = s });
            }
            if (i.Red)
            {
                u.Inspect = !u.Inspect;
                ev.Add(new Ev { Kind = EvKind.Inspect, Seat = s });
            }
            if (i.Green && PhaseTicks > 20)
            {
                Heroes[s].Deck.Add(new CardRef(u.Offer[u.Cursor]));
                u.Done = true;
                u.Inspect = false;
                u.Pick = u.Cursor;
                ev.Add(new Ev { Kind = EvKind.Pick, Seat = s, Card = u.Offer[u.Cursor] });
            }
            else if (i.Blue && PhaseTicks > 20)
            {
                u.Done = true;
                u.Inspect = false;
                u.Pick = -1;
                ev.Add(new Ev { Kind = EvKind.Skip, Seat = s });
            }
        }
        if (Ui.All(u => u.Done)) DoneAfter(40, () => AfterRewards(ev));
    }

    private int doneAt = -1;

    /// <summary>Leaves a screen a moment after both seats are finished, so the last choice can be seen.</summary>
    private void DoneAfter(int ticks, Action then)
    {
        if (doneAt < 0) doneAt = PhaseTicks;
        if (PhaseTicks - doneAt < ticks) return;
        doneAt = -1;
        then();
    }

    /// <summary>The cards in a hero's deck that the deck picker lists, for upgrading or removing.</summary>
    public List<int> PickList(int seat) =>
        Heroes[seat].Deck.Select((c, i) => (c, i)).Where(o => Phase != RPhase.Rest || !o.c.Up).Select(o => o.i).ToList();

    private bool StepPicker(int s, SeatInput i, List<Ev> ev, Action<int> chosen)
    {
        var u = Ui[s];
        if (u.Sub != 1) return false;
        var list = PickList(s);
        if (list.Count == 0)
        {
            u.Sub = 0;
            return true;
        }
        if (i.Left || i.Right)
        {
            u.Pick = (u.Pick + (i.Right ? 1 : -1) + list.Count) % list.Count;
            ev.Add(new Ev { Kind = EvKind.Cursor, Seat = s });
        }
        u.Pick = Math.Clamp(u.Pick, 0, list.Count - 1);
        if (i.Red)
        {
            u.Inspect = !u.Inspect;
            ev.Add(new Ev { Kind = EvKind.Inspect, Seat = s });
        }
        if (i.Blue)
        {
            u.Sub = 0;
            u.Inspect = false;
            ev.Add(new Ev { Kind = EvKind.Cursor, Seat = s, Tag = "BACK" });
        }
        else if (i.Green)
        {
            u.Sub = 0;
            u.Inspect = false;
            chosen(list[u.Pick]);
        }
        return true;
    }

    private void StepRest(SeatInput[] inp, List<Ev> ev)
    {
        for (var s = 0; s < 2; s++)
        {
            var u = Ui[s];
            var i = inp[s];
            var h = Heroes[s];
            if (u.Done) continue;
            var seat = s;
            if (StepPicker(s, i, ev, idx =>
                {
                    h.Deck[idx] = h.Deck[idx] with { Up = true };
                    Ui[seat].Done = true;
                    Ui[seat].Result = "UPGRADED";
                    ev.Add(new Ev { Kind = EvKind.Upgrade, Seat = seat, Card = h.Deck[idx].Id });
                })) continue;
            if (i.Left || i.Right)
            {
                u.Cursor = 1 - u.Cursor;
                ev.Add(new Ev { Kind = EvKind.Cursor, Seat = s });
            }
            if (!i.Green || PhaseTicks < 20) continue;
            if (u.Cursor == 0)
            {
                var heal = h.MaxHp * (Charms.Contains("hearth") ? 45 : 30) / 100;
                h.Hp = Math.Min(h.MaxHp, h.Hp + heal);
                u.Done = true;
                u.Result = "HEALED";
                ev.Add(new Ev { Kind = EvKind.RestHeal, Seat = s, V = heal });
            }
            else if (PickList(s).Count > 0)
            {
                u.Sub = 1;
                u.Pick = 0;
                ev.Add(new Ev { Kind = EvKind.Cursor, Seat = s, Tag = "OPEN" });
            }
            else ev.Add(new Ev { Kind = EvKind.Error, Seat = s });
        }
        if (Ui.All(u => u.Done)) DoneAfter(50, ToMap);
    }

    /// <summary>Shop slots: 0-2 the seat's cards, 3 the charm, 4 a heal, 5 removing a card.</summary>
    public const int ShopSlots = 6;

    public int ShopPrice(int s, int slot) => slot switch
    {
        < 3 => Ui[s].Price[slot],
        3 => CharmPrice,
        4 => HealPrice,
        _ => RemovePrice,
    };

    public bool ShopSoldOut(int s, int slot) => slot switch
    {
        < 3 => Ui[s].Sold[slot],
        3 => ShopCharm == null,
        4 => Ui[s].HealBought,
        _ => Ui[s].RemoveBought,
    };

    private void StepShop(SeatInput[] inp, List<Ev> ev)
    {
        for (var s = 0; s < 2; s++)
        {
            var u = Ui[s];
            var i = inp[s];
            var h = Heroes[s];
            if (u.Done) continue;
            var seat = s;
            if (StepPicker(s, i, ev, idx =>
                {
                    if (Gold < RemovePrice || h.Deck.Count <= 5)
                    {
                        ev.Add(new Ev { Kind = EvKind.Error, Seat = seat });
                        return;
                    }
                    Gold -= RemovePrice;
                    var gone = h.Deck[idx];
                    h.Deck.RemoveAt(idx);
                    Ui[seat].RemoveBought = true;
                    ev.Add(new Ev { Kind = EvKind.Buy, Seat = seat, Card = gone.Id, Tag = "REMOVE" });
                })) continue;
            if (i.Left || i.Right)
            {
                u.Cursor = (u.Cursor + (i.Right ? 1 : -1) + ShopSlots) % ShopSlots;
                ev.Add(new Ev { Kind = EvKind.Cursor, Seat = s });
            }
            if (i.Red && (u.Cursor < 3 || (u.Cursor == 3 && ShopCharm != null)))
            {
                u.Inspect = !u.Inspect;
                ev.Add(new Ev { Kind = EvKind.Inspect, Seat = s });
            }
            if (i.Blue && PhaseTicks > 20)
            {
                u.Done = true;
                u.Inspect = false;
                ev.Add(new Ev { Kind = EvKind.Skip, Seat = s });
                continue;
            }
            if (!i.Green || PhaseTicks < 20) continue;
            var slot = u.Cursor;
            var price = ShopPrice(s, slot);
            if (ShopSoldOut(s, slot) || Gold < price || (slot == 4 && h.Hp >= h.MaxHp) || (slot == 5 && h.Deck.Count <= 5))
            {
                ev.Add(new Ev { Kind = EvKind.Error, Seat = s });
                continue;
            }
            switch (slot)
            {
                case < 3:
                    Gold -= price;
                    u.Sold[slot] = true;
                    h.Deck.Add(new CardRef(u.Offer[slot]));
                    ev.Add(new Ev { Kind = EvKind.Buy, Seat = s, Card = u.Offer[slot] });
                    break;
                case 3:
                    Gold -= price;
                    Charms.Add(ShopCharm!);
                    ev.Add(new Ev { Kind = EvKind.Charm, Seat = s, Tag = ShopCharm });
                    ShopCharm = null;
                    break;
                case 4:
                    Gold -= price;
                    u.HealBought = true;
                    if (h.Down) h.Down = false;
                    h.Hp = Math.Min(h.MaxHp, h.Hp + HealAmount);
                    ev.Add(new Ev { Kind = EvKind.Buy, Seat = s, Tag = "HEAL" });
                    break;
                default:
                    u.Sub = 1;
                    u.Pick = 0;
                    ev.Add(new Ev { Kind = EvKind.Cursor, Seat = s, Tag = "OPEN" });
                    break;
            }
            u.Inspect = false;
        }
        if (Ui.All(u => u.Done)) DoneAfter(30, ToMap);
    }

    private void StepEvent(SeatInput[] inp, List<Ev> ev)
    {
        for (var s = 0; s < 2; s++)
        {
            var u = Ui[s];
            var i = inp[s];
            if (u.Done) continue;
            if (i.Left || i.Right || i.Up || i.Down)
            {
                u.Cursor = 1 - u.Cursor;
                ev.Add(new Ev { Kind = EvKind.Cursor, Seat = s });
            }
            if (i.Green && PhaseTicks > 30)
            {
                u.Done = true;
                u.Pick = u.Cursor;
                ev.Add(new Ev { Kind = EvKind.Choose, Seat = s, V = u.Cursor });
            }
        }
        if (Ui.All(u => u.Done)) DoneAfter(20, () => ResolveEvent(ev));
    }

    private void ResolveEvent(List<Ev> ev)
    {
        var e = Event!;
        var picks = Ui.Select(u => u.Pick).ToArray();
        var results = new string[2];
        for (var s = 0; s < 2; s++)
        {
            var h = Heroes[s];
            var p = picks[s];
            results[s] = "NOTHING";
            switch (e.Id)
            {
                case "shrine":
                    if (p == 0)
                    {
                        if (h.Down) { h.Down = false; h.Hp = 0; }
                        h.Hp = Math.Min(h.MaxHp, h.Hp + 8);
                        results[s] = "HEALED 8";
                    }
                    else
                    {
                        var up = h.Deck.Select((c, i) => (c, i)).Where(o => !o.c.Up).ToList();
                        if (h.Down || up.Count == 0) break;
                        h.Hp = Math.Max(1, h.Hp - 5);
                        var pick = up[rnd.Next(up.Count)];
                        h.Deck[pick.i] = pick.c with { Up = true };
                        results[s] = pick.c.Def.Name + "+";
                    }
                    break;
                case "well":
                    if (p == 0 && Gold >= 25)
                    {
                        Gold -= 25;
                        results[s] = "SPLASH";
                    }
                    break;
                case "peddler":
                    if (p == 0 && !h.Down && h.Hp > 6)
                    {
                        h.Hp -= 6;
                        Gold += 30;
                        results[s] = "+30 $";
                    }
                    break;
                case "cache":
                    if (p == 0)
                    {
                        var id = Cards.Pool[s][rnd.Next(Cards.Pool[s].Length)];
                        h.Deck.Add(new CardRef(id));
                        results[s] = Cards.Get(id).Name;
                    }
                    break;
            }
        }
        if (e.Id == "well" && picks[0] == 0 && picks[1] == 0 && results[0] == "SPLASH" && results[1] == "SPLASH")
        {
            var c = RandomCharm();
            if (c != null)
            {
                Charms.Add(c);
                NewCharm = c;
                results[0] = results[1] = Bits.Charms.Get(c).Name;
                ev.Add(new Ev { Kind = EvKind.Charm, Tag = c });
            }
        }
        SetPhase(RPhase.EventResult);
        for (var s = 0; s < 2; s++) Ui[s].Result = results[s];
        ev.Add(new Ev { Kind = EvKind.Choose, Tag = "RESULT" });
    }

    // ---------- Saving ----------

    public SaveData ToSave() => new()
    {
        Seed = Seed,
        Floor = Floor,
        Col = Col,
        Node = Node,
        Trail = Trail.SelectMany(t => new[] { t.Col, t.Node }).ToList(),
        Gold = Gold,
        Charms = Charms.ToList(),
        Score = Score,
        TieTurn = TieTurn,
        Rooms = Rooms,
        Hp = Heroes.Select(h => h.Hp).ToList(),
        Down = Heroes.Select(h => h.Down).ToList(),
        Decks = Heroes.Select(h => h.Deck.Select(c => c.Up ? c.Id + "+" : c.Id).ToList()).ToList(),
    };

    private void Restore(SaveData d)
    {
        Seed = d.Seed;
        rnd = new Random(d.Seed * 13 + d.Rooms * 101 + 3);
        Floor = Math.Clamp(d.Floor, 0, Floors - 1);
        floorSeed = Seed * 31 + Floor * 977 + 5;
        Map = new FloorMap(floorSeed);
        Col = d.Col;
        Node = d.Node;
        Trail.Clear();
        for (var i = 0; i + 1 < d.Trail.Count; i += 2) Trail.Add((d.Trail[i], d.Trail[i + 1]));
        Gold = d.Gold;
        Charms.Clear();
        foreach (var c in d.Charms) Charms.Add(c);
        Score = d.Score;
        TieTurn = d.TieTurn;
        Rooms = d.Rooms;
        for (var s = 0; s < 2; s++)
        {
            var h = Heroes[s];
            h.Hp = d.Hp[s];
            h.Down = d.Down[s];
            h.Deck.Clear();
            foreach (var id in d.Decks[s]) h.Deck.Add(new CardRef(id.TrimEnd('+'), id.EndsWith('+')));
        }
        SetPhase(RPhase.Map);
    }

    /// <summary>Checks a save could be continued: known cards and charms, a sane floor and position.</summary>
    public static bool Valid(SaveData d)
    {
        try
        {
            if (d.Floor < 0 || d.Floor >= Floors || d.Hp.Count != 2 || d.Down.Count != 2 || d.Decks.Count != 2) return false;
            if (d.Decks.Any(deck => deck.Count == 0 || deck.Any(id => Cards.Every.All(c => c.Id != id.TrimEnd('+'))))) return false;
            if (d.Charms.Any(c => Bits.Charms.All.All(x => x.Id != c))) return false;
            var map = new FloorMap(d.Seed * 31 + d.Floor * 977 + 5);
            if (d.Col >= 0 && (d.Col >= FloorMap.Columns - 1 || d.Node < 0 || d.Node >= map.Cols[d.Col].Count)) return false;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
