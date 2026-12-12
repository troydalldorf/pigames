namespace HotPass.Bits;

/// <summary>An ingredient. Tomato and greens are chopped on a board, noodles boiled in a pot, meat grilled.</summary>
public enum Part { Tomato, Greens, Noodles, Meat }

public enum Prep { Raw, Done, Burnt }

public enum ItemKind { Food, Plate, Extinguisher }

/// <summary>Something a cook can carry: an ingredient, a plate (holding up to two done parts) or the extinguisher.</summary>
public sealed class Item
{
    public ItemKind Kind;
    public Part Part;
    public Prep Prep;
    /// <summary>Chopping progress 0..1 on a board; on the heat, 1 is done and higher heads for burnt.</summary>
    public float Progress;
    /// <summary>A burnt grill item lights the grill once; after the fire's out it only smokes.</summary>
    public bool Ignited;
    public readonly List<Part> Parts = new();

    public static Item Food(Part p) => new() { Kind = ItemKind.Food, Part = p };
    public static Item Plate() => new() { Kind = ItemKind.Plate };
    public static Item Extinguisher() => new() { Kind = ItemKind.Extinguisher };

    public bool IsFood => Kind == ItemKind.Food;
    public bool IsComponent => Kind == ItemKind.Food && Prep == Prep.Done;
    public bool Choppable => Kind == ItemKind.Food && Part is Part.Tomato or Part.Greens;
}

public sealed record Recipe(string Name, Part A, Part B)
{
    public bool Has(Part p) => A == p || B == p;

    /// <summary>True if <paramref name="parts"/> (no more than two) can still become this dish.</summary>
    public bool Fits(IReadOnlyList<Part> parts)
    {
        if (parts.Count > 2) return false;
        if (parts.Count == 0) return true;
        if (parts.Count == 1) return Has(parts[0]);
        return (parts[0] == A && parts[1] == B) || (parts[0] == B && parts[1] == A);
    }

    public bool Complete(IReadOnlyList<Part> parts) => parts.Count == 2 && Fits(parts);
}

public sealed class Order
{
    public required Recipe Recipe;
    public required int Total;
    public int Left;
    public int Id;
    /// <summary>Ticks since the ticket came in, for its slide-in.</summary>
    public int Age;
}

/// <summary>A kitchen tile. '.' floor, ' ' outside, '#' counter, '=' pass counter, 'E' counter with the extinguisher's hook,
/// 'T' 'G' 'N' 'M' crates, 'B' board, 'P' pot, 'R' grill, 'S' plate rack, 'H' hatch, 'X' bin.</summary>
public sealed class Tile
{
    public char Ch;
    public int X, Y;
    public Item? Item;
    public float Fire;
    public int Spread;

    public bool IsFloor => Ch == '.';
    public bool IsStation => Ch is not '.' and not ' ';
    public bool CanHold => Ch is '#' or '=' or 'E' or 'B' or 'P' or 'R';
    public bool IsCrate => Ch is 'T' or 'G' or 'N' or 'M';
    public bool IsCounter => Ch is '#' or '=' or 'E';
}

public struct ChefInput
{
    public int Dx, Dy;
    public bool Red, Green, Blue;
}

public sealed class Chef
{
    public int Seat;
    /// <summary>Centre, in tiles.</summary>
    public float X, Y;
    public int Fx, Fy = -1;
    public Item? Hold;
    public int Dash, DashCd, BlueHeld, Busy, Walked;
    public bool WasRed, WasBlue;
    public float Speed = 1;
    /// <summary>Set while this cook is working a board or spraying, for the lights and the draw.</summary>
    public bool Working;

    public (int X, int Y) Faced => ((int)MathF.Floor(X + Fx * 0.8f), (int)MathF.Floor(Y + Fy * 0.8f));
}

/// <summary>An ingredient in the air.</summary>
public sealed class Throw
{
    public required Item Item;
    public float X, Y, Vx, Vy, Travel;
    public int Seat;
}

public enum Ev
{
    Pick, Place, Plated, Serve, Chop, Chopped, Cooked, Burnt, Ignite, Spread, Out, Spray, Bin, OrderIn, OrderMissed,
    Throw, Catch, Spill, Dash, Bump, Wrong, Done,
}

public readonly record struct KitchenEvent(Ev Kind, float X, float Y, int Seat = -1, int Value = 0);

/// <summary>
/// The rules of a shift: a tile grid of stations, two cooks, tickets on a rail, cooking, burning
/// and fire, coins. Runs in fixed 60-a-second ticks; knows nothing of screens or controllers.
/// </summary>
public sealed class Kitchen
{
    // ---------- Tuning ----------
    public const int Tps = 60;
    public const int ShiftTicks = 180 * Tps;
    public const int OrderTicks = 60 * Tps;
    /// <summary>Tickets come every 12 s at the start of a shift and every 6.5 s by the end.</summary>
    public const int SpawnTicks = 12 * Tps, SpawnTicksLate = 13 * Tps / 2;
    public const int MaxOrders = 4;
    public const int ChopTicks = 80;
    public const float PotRate = 1f / 300, PotBurn = 2.3f;
    public const float GrillRate = 1f / 240, GrillBurn = 2.0f, GrillIgnite = 2.45f;
    public const int SpreadTicks = 420, MaxFires = 6;
    public const float SprayRate = 0.016f;
    public const float Walk = 0.07f, DashSpeed = 0.18f;
    public const int DashTicks = 9, DashCooldown = 40, ThrowHold = 10;
    public const float ThrowSpeed = 0.2f, ThrowRange = 4.5f;
    public const int Base = 20, MaxTip = 10, MissPenalty = 10;
    public const float Radius = 0.3f;

    public readonly int W, H;
    public readonly Tile[] Tiles;
    public readonly List<Tile> Stations = new();
    public readonly Chef[] Chefs;
    public readonly List<Order> Orders = new();
    public readonly List<Throw> Throws = new();
    public readonly List<KitchenEvent> Events = new();
    public readonly KitchenPlan Plan;
    public readonly bool Versus;
    public readonly int[] Coins = new int[2];
    public int Clock = ShiftTicks, Ticks, Served, Missed;
    private readonly Random random;
    private int spawn = SpawnTicks, nextId;

    public Kitchen(KitchenPlan plan, int seats, bool versus, int seed)
    {
        Plan = plan;
        Versus = versus;
        random = new Random(seed);
        H = plan.Rows.Length;
        W = plan.Rows[0].Length;
        Tiles = new Tile[W * H];
        for (var y = 0; y < H; y++)
        for (var x = 0; x < W; x++)
        {
            var t = new Tile { Ch = plan.Rows[y][x], X = x, Y = y };
            if (t.Ch == 'E') t.Item = Item.Extinguisher();
            Tiles[y * W + x] = t;
            if (t.IsStation) Stations.Add(t);
        }
        Chefs = new Chef[seats];
        for (var i = 0; i < seats; i++)
        {
            var (sx, sy) = plan.Starts[i];
            Chefs[i] = new Chef { Seat = i, X = sx + 0.5f, Y = sy + 0.5f, Fy = i == 0 ? -1 : 1 };
        }
        NewOrder();
        NewOrder();
    }

    public Tile? At(int x, int y) => x >= 0 && y >= 0 && x < W && y < H ? Tiles[y * W + x] : null;
    public bool Floor(int x, int y) => At(x, y)?.IsFloor == true;
    public bool Over => Clock <= 0;
    public int Fires => Stations.Count(t => t.Fire > 0);

    /// <summary>Which seat's half a tile belongs to in versus (the left half is P1's); -1 when shared.</summary>
    public int Side(int x) => !Versus ? -1 : x < W / 2 ? 0 : x > W / 2 ? 1 : -1;

    public bool CanAdd(IReadOnlyList<Part> plate, Part p)
    {
        if (plate.Count >= 2) return false;
        var probe = plate.Append(p).ToArray();
        return Orders.Any(o => o.Recipe.Fits(probe));
    }

    public int Matching(IReadOnlyList<Part> plate) => Orders.FindIndex(o => o.Recipe.Complete(plate));

    private void NewOrder()
    {
        var r = Plan.Recipes[random.Next(Plan.Recipes.Length)];
        // Avoid three of the same dish in a row on the rail.
        if (Orders.Count >= 2 && Orders[^1].Recipe == r && Orders[^2].Recipe == r) r = Plan.Recipes[(Array.IndexOf(Plan.Recipes, r) + 1) % Plan.Recipes.Length];
        var t = (int)(OrderTicks * Plan.OrderScale);
        Orders.Add(new Order { Recipe = r, Total = t, Left = t, Id = nextId++ });
        Events.Add(new KitchenEvent(Ev.OrderIn, 0, Orders.Count - 1));
    }

    private void Emit(Ev e, float x, float y, int seat = -1, int v = 0) => Events.Add(new KitchenEvent(e, x, y, seat, v));

    // ---------- Step ----------

    public void Step(ReadOnlySpan<ChefInput> inputs)
    {
        Events.Clear();
        if (Over) return;
        Ticks++;
        // Take turns moving first, so neither seat wins every same-tick race.
        for (var n = 0; n < Chefs.Length; n++)
        {
            var i = (n + Ticks) % Chefs.Length;
            StepChef(Chefs[i], i < inputs.Length ? inputs[i] : default);
        }
        StepThrows();
        StepHeat();
        StepFire();
        StepOrders();
        Clock--;
    }

    private void StepChef(Chef c, ChefInput i)
    {
        if (c.DashCd > 0) c.DashCd--;
        int dx = Math.Sign(i.Dx), dy = Math.Sign(i.Dy);
        if (dx != 0 || dy != 0)
        {
            // Face along the axis just pushed; on a diagonal keep the axis already faced if it's one of the two.
            if (dx != 0 && dy != 0)
            {
                if (c.Fx == dx && c.Fy == 0) { }
                else if (c.Fy == dy && c.Fx == 0) { }
                else { c.Fx = dx; c.Fy = 0; }
            }
            else { c.Fx = dx; c.Fy = dy; }
        }
        // Blue: tap to dash; with a raw ingredient in hand, hold to throw it.
        var raw = c.Hold is { Kind: ItemKind.Food, Prep: Prep.Raw };
        if (i.Blue)
        {
            c.BlueHeld++;
            if (!c.WasBlue && !raw) StartDash(c);
        }
        else
        {
            if (c.WasBlue && raw)
            {
                if (c.BlueHeld >= ThrowHold) DoThrow(c);
                else StartDash(c);
            }
            c.BlueHeld = 0;
        }
        c.WasBlue = i.Blue;

        float mx = dx, my = dy;
        var len = MathF.Sqrt(mx * mx + my * my);
        if (len > 0) { mx /= len; my /= len; }
        var sp = Walk * c.Speed;
        if (c.Dash > 0)
        {
            c.Dash--;
            sp = DashSpeed;
            if (len == 0) { mx = c.Fx; my = c.Fy; }
        }
        if (len > 0 || c.Dash > 0) c.Walked++;
        var other = Chefs.FirstOrDefault(o => o != c);
        bool Free(float x, float y)
        {
            foreach (var (a, b) in Corners)
                if (!Floor((int)MathF.Floor(x + a), (int)MathF.Floor(y + b))) return false;
            // Cooks don't walk through each other, but one already overlapping can walk out.
            if (other != null)
            {
                var d2 = (other.X - x) * (other.X - x) + (other.Y - y) * (other.Y - y);
                var was = (other.X - c.X) * (other.X - c.X) + (other.Y - c.Y) * (other.Y - c.Y);
                if (d2 < 0.55f * 0.55f && d2 < was) return false;
            }
            return true;
        }
        if (mx != 0 && Free(c.X + mx * sp, c.Y)) c.X += mx * sp;
        if (my != 0 && Free(c.X, c.Y + my * sp)) c.Y += my * sp;

        if (i.Red && !c.WasRed)
        {
            var (tx, ty) = c.Faced;
            if (!Red(c, tx, ty)) Emit(Ev.Wrong, tx, ty, c.Seat);
        }
        c.WasRed = i.Red;
        c.Working = i.Green && Green(c);
    }

    private static readonly (float, float)[] Corners = { (-Radius, -Radius), (Radius, -Radius), (-Radius, Radius), (Radius, Radius) };

    private void StartDash(Chef c)
    {
        if (c.DashCd > 0) return;
        c.Dash = DashTicks;
        c.DashCd = DashCooldown;
        Emit(Ev.Dash, c.X, c.Y, c.Seat);
    }

    private void DoThrow(Chef c)
    {
        var it = c.Hold!;
        c.Hold = null;
        Throws.Add(new Throw { Item = it, X = c.X + c.Fx * 0.5f, Y = c.Y + c.Fy * 0.5f, Vx = c.Fx * ThrowSpeed, Vy = c.Fy * ThrowSpeed, Seat = c.Seat });
        Emit(Ev.Throw, c.X, c.Y, c.Seat);
    }

    /// <summary>Red on the tile in front: grab, drop, plate, serve or bin. False if nothing happened.</summary>
    public bool Red(Chef c, int tx, int ty)
    {
        var s = At(tx, ty);
        if (s == null || !s.IsStation || s.Fire > 0) return false;
        var h = c.Hold;
        if (h == null)
        {
            if (s.IsCrate)
            {
                c.Hold = Item.Food(s.Ch switch { 'T' => Part.Tomato, 'G' => Part.Greens, 'N' => Part.Noodles, _ => Part.Meat });
                Emit(Ev.Pick, tx, ty, c.Seat);
                return true;
            }
            if (s.Ch == 'S')
            {
                c.Hold = Item.Plate();
                Emit(Ev.Pick, tx, ty, c.Seat);
                return true;
            }
            if (s.Item != null)
            {
                c.Hold = s.Item;
                s.Item = null;
                Emit(Ev.Pick, tx, ty, c.Seat);
                return true;
            }
            return false;
        }
        if (s.Ch == 'H')
        {
            if (h.Kind != ItemKind.Plate) return false;
            var o = Matching(h.Parts);
            if (o < 0) return false;
            Serve(c, o, tx, ty);
            c.Hold = null;
            return true;
        }
        if (s.Ch == 'X')
        {
            if (h.Kind == ItemKind.Extinguisher) return false;
            if (h.Kind == ItemKind.Plate)
            {
                if (h.Parts.Count == 0) return false;
                h.Parts.Clear();
            }
            else c.Hold = null;
            Emit(Ev.Bin, tx, ty, c.Seat);
            return true;
        }
        if (!s.CanHold) return false;
        if (s.Item != null)
        {
            var it = s.Item;
            if (it.Kind == ItemKind.Plate && h.IsComponent && CanAdd(it.Parts, h.Part))
            {
                it.Parts.Add(h.Part);
                c.Hold = null;
                Emit(Ev.Plated, tx, ty, c.Seat, (int)h.Part);
                return true;
            }
            if (h.Kind == ItemKind.Plate && it.IsComponent && CanAdd(h.Parts, it.Part))
            {
                h.Parts.Add(it.Part);
                s.Item = null;
                Emit(Ev.Plated, tx, ty, c.Seat, (int)it.Part);
                return true;
            }
            return false;
        }
        if (!Accepts(s, h)) return false;
        s.Item = h;
        c.Hold = null;
        Emit(Ev.Place, tx, ty, c.Seat);
        return true;
    }

    private static bool Accepts(Tile s, Item h) => s.Ch switch
    {
        'P' => h is { Kind: ItemKind.Food, Part: Part.Noodles },
        'R' => h is { Kind: ItemKind.Food, Part: Part.Meat },
        _ => s.CanHold,
    };

    /// <summary>Green held: chop on a board, or spray with the extinguisher. True while it's doing something.</summary>
    public bool Green(Chef c)
    {
        if (c.Hold?.Kind == ItemKind.Extinguisher)
        {
            for (var k = 1; k <= 2; k++)
            {
                var s = At((int)MathF.Floor(c.X + c.Fx * (k - 0.2f)), (int)MathF.Floor(c.Y + c.Fy * (k - 0.2f)));
                if (s == null || s.Fire <= 0) continue;
                s.Fire -= SprayRate;
                if (s.Fire <= 0)
                {
                    s.Fire = 0;
                    s.Spread = 0;
                    Emit(Ev.Out, s.X, s.Y, c.Seat);
                }
            }
            if (Ticks % 6 == 0) Emit(Ev.Spray, c.X, c.Y, c.Seat);
            return true;
        }
        if (c.Hold != null) return false;
        var (tx, ty) = c.Faced;
        var b = At(tx, ty);
        if (b is not { Ch: 'B', Fire: <= 0, Item: { } it } || !it.Choppable || it.Prep != Prep.Raw) return false;
        it.Progress += 1f / ChopTicks;
        if (Ticks % 10 == 0) Emit(Ev.Chop, tx, ty, c.Seat, (int)it.Part);
        if (it.Progress >= 1)
        {
            it.Prep = Prep.Done;
            it.Progress = 0;
            Emit(Ev.Chopped, tx, ty, c.Seat, (int)it.Part);
        }
        return true;
    }

    private void Serve(Chef c, int o, int tx, int ty)
    {
        var od = Orders[o];
        var tip = (int)MathF.Ceiling((float)od.Left / od.Total * MaxTip);
        var amount = Base + tip;
        Coins[Versus ? c.Seat : 0] += amount;
        Served++;
        Orders.RemoveAt(o);
        Emit(Ev.Serve, tx, ty, c.Seat, amount);
        Emit(Ev.Done, 0, o, c.Seat);
        if (Orders.Count == 0) { NewOrder(); spawn = SpawnTicks; }
    }

    private void StepThrows()
    {
        for (var i = Throws.Count - 1; i >= 0; i--)
        {
            var t = Throws[i];
            t.X += t.Vx;
            t.Y += t.Vy;
            t.Travel += ThrowSpeed;
            // A cook with empty hands, other than the thrower at the start, catches it.
            var catcher = Chefs.FirstOrDefault(c => c.Hold == null && (c.Seat != t.Seat || t.Travel > 1.2f) && MathF.Abs(c.X - t.X) < 0.55f && MathF.Abs(c.Y - t.Y) < 0.55f);
            if (catcher != null)
            {
                catcher.Hold = t.Item;
                Throws.RemoveAt(i);
                Emit(Ev.Catch, t.X, t.Y, catcher.Seat);
                continue;
            }
            var s = At((int)MathF.Floor(t.X), (int)MathF.Floor(t.Y));
            if (s == null || !s.IsFloor)
            {
                if (s != null && s.Fire <= 0 && s.Item == null && s.CanHold && Accepts(s, t.Item))
                {
                    s.Item = t.Item;
                    Emit(Ev.Place, s.X, s.Y, t.Seat);
                }
                else Emit(Ev.Spill, t.X, t.Y, t.Seat);
                Throws.RemoveAt(i);
                continue;
            }
            if (t.Travel >= ThrowRange)
            {
                Emit(Ev.Spill, t.X, t.Y, t.Seat);
                Throws.RemoveAt(i);
            }
        }
    }

    private void StepHeat()
    {
        foreach (var t in Stations)
        {
            var it = t.Item;
            if (it == null || t.Fire > 0 || it.Kind != ItemKind.Food) continue;
            if (t.Ch == 'P' && it.Part == Part.Noodles && it.Prep != Prep.Burnt)
            {
                it.Progress += PotRate;
                if (it.Prep == Prep.Raw && it.Progress >= 1) { it.Prep = Prep.Done; Emit(Ev.Cooked, t.X, t.Y); }
                if (it.Progress >= PotBurn) { it.Prep = Prep.Burnt; Emit(Ev.Burnt, t.X, t.Y); }
            }
            else if (t.Ch == 'R' && it.Part == Part.Meat)
            {
                it.Progress += GrillRate;
                if (it.Prep == Prep.Raw && it.Progress >= 1) { it.Prep = Prep.Done; Emit(Ev.Cooked, t.X, t.Y); }
                if (it.Prep == Prep.Done && it.Progress >= GrillBurn) { it.Prep = Prep.Burnt; Emit(Ev.Burnt, t.X, t.Y); }
                if (it.Prep == Prep.Burnt && !it.Ignited && it.Progress >= GrillIgnite)
                {
                    it.Ignited = true;
                    t.Fire = 1;
                    t.Spread = 0;
                    Emit(Ev.Ignite, t.X, t.Y);
                }
            }
        }
    }

    private void StepFire()
    {
        var fires = Fires;
        foreach (var t in Stations)
        {
            if (t.Fire <= 0) continue;
            if (++t.Spread < SpreadTicks || fires >= MaxFires) continue;
            t.Spread = 0;
            var options = new List<Tile>();
            foreach (var (dx, dy) in Dirs)
                if (At(t.X + dx, t.Y + dy) is { IsStation: true, Fire: <= 0, Ch: not 'H' } n) options.Add(n);
            if (options.Count == 0) continue;
            var n2 = options[random.Next(options.Count)];
            n2.Fire = 1;
            n2.Spread = 0;
            fires++;
            Emit(Ev.Spread, n2.X, n2.Y);
        }
    }

    public static readonly (int, int)[] Dirs = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    private void StepOrders()
    {
        for (var i = Orders.Count - 1; i >= 0; i--)
        {
            var o = Orders[i];
            o.Age++;
            if (--o.Left > 0) continue;
            Orders.RemoveAt(i);
            Missed++;
            if (!Versus) Coins[0] = Math.Max(0, Coins[0] - MissPenalty);
            Emit(Ev.OrderMissed, 0, i, -1, o.Id);
        }
        if (--spawn <= 0)
        {
            var late = 1 - (float)Clock / ShiftTicks;
            spawn = (int)((SpawnTicks + (SpawnTicksLate - SpawnTicks) * late) * Plan.SpawnScale);
            if (Orders.Count < MaxOrders) NewOrder();
        }
        if (Orders.Count == 0) NewOrder();
    }
}
