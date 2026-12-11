namespace Tidecoil.Bits;

public enum Power { None, Ebb, Flare, Prism }

public sealed class Pearl
{
    /// <summary>How far along its channel, in pixels.</summary>
    public float S;
    public int Color;
    public Power Power;
    /// <summary>1 when a shot has just landed, falling to 0 as it settles into the chain from where it hit.</summary>
    public float Settle;
    public float FromX, FromY;
}

/// <summary>A string of pearls on one channel, pushed from its tail toward the Maw.</summary>
public sealed class Chain
{
    public Chain(Track track, int pearls, float speed)
    {
        Track = track;
        Left = pearls;
        Speed = speed;
    }

    public Track Track { get; }
    public readonly List<Pearl> Pearls = new();
    /// <summary>Pearls still to come out; int.MaxValue in the duel, which never runs dry.</summary>
    public int Left;
    public float Speed;
    public bool Intro = true, Sinking;
    public int Combo, Ebb, LastOwner, LastColor = -1, Surged;
    public float Push;
    /// <summary>The furthest the head has come this stage, as a share of the channel.</summary>
    public float Furthest;

    public float Head => Pearls.Count > 0 ? Pearls[^1].S : 0;
    public float Danger => Pearls.Count == 0 ? 0 : Math.Max(0, Head) / Track.Length;
    public bool Empty => Left <= 0 && Pearls.Count == 0;
}

public sealed class Shot
{
    public float X, Y, Vy;
    /// <summary>-1 for a prism shot, which takes the colour of whatever it hits.</summary>
    public int Color;
    public int Owner;
}

/// <summary>A diving bell on its rail: player 1 along the bottom firing up, player 2 along the top firing down.</summary>
public sealed class Bell
{
    public Bell(int id)
    {
        Id = id;
        X = 31.5f;
    }

    public int Id { get; }
    public float X;
    public int Dir => Id == 0 ? -1 : 1;
    /// <summary>Where shots leave from.</summary>
    public float MuzzleY => Id == 0 ? 57.5f : 6.5f;
    public int Current = -1, Next = -1, Cool;
    public bool Prism;
}

public enum BoardEvent { Burst, Combo, Thread, Power, Fire, Land, Surge, Swallow }

public readonly record struct BoardFx(BoardEvent Kind, float X, float Y, int Color, int Value, int Owner);

/// <summary>What one bell does this tick: how far to slide (screen pixels) and whether to fire or swap.</summary>
public struct BellInput
{
    public float Dx;
    public bool Fire, Swap;
}

/// <summary>
/// Tidecoil's rules, with no drawing and no clock: chains creeping toward their Maws, shots flying
/// straight from the bells, matches, the gap pull-back and its combos, power pearls, and in the duel
/// the surge each burst sends down the rival's channel. Call <see cref="Step"/> 60 times a second.
/// </summary>
public sealed class Board
{
    public const float Gap = 4, ShotSpeed = 2.4f, HitRadius = 3.2f, RollSpeed = 1.3f;
    public const int FireCooldown = 9, PowerOdds = 30, EbbTicks = 120, ThreadBonus = 50;
    public const float MinX = 2.5f, MaxX = 61.5f;

    private readonly Random random;

    public Board(bool duel, Track[] tracks, int[] pearls, int colours, float speed, Random random)
    {
        Duel = duel;
        Colours = colours;
        this.random = random;
        Chains = tracks.Select((t, i) => new Chain(t, pearls[i], speed)).ToList();
        Bells = duel ? new[] { new Bell(0), new Bell(1) } : new[] { new Bell(0) };
        foreach (var b in Bells)
        {
            b.Current = random.Next(colours);
            b.Next = random.Next(colours);
        }
    }

    public bool Duel { get; }
    public int Colours { get; }
    public List<Chain> Chains { get; }
    public Bell[] Bells { get; }
    public readonly List<Shot> Shots = new();
    public readonly int[] Score = new int[2];
    /// <summary>What happened this tick, for the effects. Cleared at the start of each step.</summary>
    public readonly List<BoardFx> Events = new();
    /// <summary>The chain that reached its Maw, or -1.</summary>
    public int Swallowed { get; private set; } = -1;
    public bool Cleared => !Duel && Chains.All(c => c.Empty);
    public int Threads { get; private set; }
    public int BestCombo { get; private set; }
    public float Ramp { get; set; }

    /// <summary>The chain player <paramref name="id"/> must keep out of their Maw (the duel), or null in solo.</summary>
    public Chain? OwnChain(int id) => Duel ? Chains[id] : null;

    /// <summary>One tick. <paramref name="live"/> false freezes the bells (between stages, while a chain pours in).</summary>
    public void Step(BellInput[] inputs, bool live)
    {
        Events.Clear();
        for (var i = 0; i < Bells.Length; i++) StepBell(Bells[i], inputs[i], live);
        StepShots();
        for (var i = 0; i < Chains.Count; i++)
        {
            var c = Chains[i];
            if (Duel && !c.Sinking) c.Speed += Ramp;
            if (StepChain(c) && Swallowed < 0)
            {
                Swallowed = i;
                Events.Add(new BoardFx(BoardEvent.Swallow, c.Track.End.X, c.Track.End.Y, 0, i, 0));
            }
        }
        foreach (var c in Chains)
        foreach (var p in c.Pearls)
            if (p.Settle > 0) p.Settle = Math.Max(0, p.Settle - 0.2f);
    }

    /// <summary>Send every chain pouring into its Maw.</summary>
    public void Sink()
    {
        foreach (var c in Chains) c.Sinking = true;
    }

    public bool Sunk => Chains.All(c => c.Pearls.Count == 0 || !c.Sinking);

    // ---------- Bells and shots ----------

    private void StepBell(Bell b, BellInput input, bool live)
    {
        if (b.Cool > 0) b.Cool--;
        // A colour that has gone from the board is swapped for one still there, as it's no use now.
        var present = Present(b);
        if (b.Current < 0 || (present.Count > 0 && !present.Contains(b.Current))) b.Current = Deal(b);
        if (b.Next < 0 || (present.Count > 0 && !present.Contains(b.Next))) b.Next = Deal(b);
        if (!live) return;
        b.X = Math.Clamp(b.X + input.Dx, MinX, MaxX);
        if (input.Swap) (b.Current, b.Next) = (b.Next, b.Current);
        if (input.Fire && b.Cool == 0)
        {
            Shots.Add(new Shot { X = b.X, Y = b.MuzzleY, Vy = b.Dir * ShotSpeed, Color = b.Prism ? -1 : b.Current, Owner = b.Id });
            Events.Add(new BoardFx(BoardEvent.Fire, b.X, b.MuzzleY, b.Prism ? -1 : b.Current, 0, b.Id));
            b.Prism = false;
            b.Current = b.Next;
            b.Next = Deal(b);
            b.Cool = FireCooldown;
        }
    }

    /// <summary>The colours still on the channels this bell plays (all of them in solo, its own in the duel).</summary>
    public List<int> Present(Bell b)
    {
        var set = new List<int>();
        foreach (var c in Duel ? new[] { Chains[b.Id] } : Chains.ToArray())
        foreach (var p in c.Pearls)
            if (!set.Contains(p.Color)) set.Add(p.Color);
        return set;
    }

    private int Deal(Bell b)
    {
        var present = Present(b);
        return present.Count > 0 ? present[random.Next(present.Count)] : random.Next(Colours);
    }

    private void StepShots()
    {
        for (var i = Shots.Count - 1; i >= 0; i--)
        {
            var sh = Shots[i];
            sh.Y += sh.Vy;
            Chain? hitChain = null;
            var hit = -1;
            var best = HitRadius;
            foreach (var c in Chains)
            {
                if (c.Sinking) continue;
                for (var k = 0; k < c.Pearls.Count; k++)
                {
                    if (c.Pearls[k].S < 0) continue;
                    var (px, py) = c.Track.At(c.Pearls[k].S);
                    var d = MathF.Sqrt((px - sh.X) * (px - sh.X) + (py - sh.Y) * (py - sh.Y));
                    if (d < best)
                    {
                        best = d;
                        hitChain = c;
                        hit = k;
                    }
                }
            }
            if (hitChain != null)
            {
                Shots.RemoveAt(i);
                Land(hitChain, hit, sh);
                continue;
            }
            if (sh.Y < -3 || sh.Y > 67) Shots.RemoveAt(i);
        }
    }

    /// <summary>
    /// The first pearl a straight shot from (x, y0) would meet going in <paramref name="dir"/>, ignoring
    /// that the chain moves while it flies (a shot crosses the screen in under half a second).
    /// </summary>
    public (Chain Chain, int Index)? FirstHit(float x, float y0, int dir)
    {
        (Chain, int)? best = null;
        var bestDy = float.MaxValue;
        foreach (var c in Chains)
        {
            if (c.Sinking) continue;
            for (var i = 0; i < c.Pearls.Count; i++)
            {
                if (c.Pearls[i].S < 0) continue;
                var (px, py) = c.Track.At(c.Pearls[i].S);
                if (Math.Abs(px - x) > 2.4f) continue;
                var dy = (py - y0) * dir;
                if (dy > 0 && dy < bestDy)
                {
                    bestDy = dy;
                    best = (c, i);
                }
            }
        }
        return best;
    }

    private void Land(Chain c, int h, Shot sh)
    {
        var o = c.Pearls;
        var (bx, by) = c.Track.At(o[h].S - Gap);
        var (ax, ay) = c.Track.At(o[h].S + Gap);
        var after = (ax - sh.X) * (ax - sh.X) + (ay - sh.Y) * (ay - sh.Y) < (bx - sh.X) * (bx - sh.X) + (by - sh.Y) * (by - sh.Y);
        var color = sh.Color < 0 ? o[h].Color : sh.Color;
        var idx = after ? h + 1 : h;
        var (hx, hy) = c.Track.At(o[h].S);
        o.Insert(idx, new Pearl { S = after ? o[h].S + Gap : o[h].S, Color = color, Settle = 1, FromX = sh.X, FromY = sh.Y });
        for (var i = idx + 1; i < o.Count; i++)
        {
            if (o[i].S < o[i - 1].S + Gap) o[i].S = o[i - 1].S + Gap;
            else break;
        }
        c.LastOwner = sh.Owner;
        c.Combo = 0;
        Events.Add(new BoardFx(BoardEvent.Land, hx, hy, color, 0, sh.Owner));
        if (Threaded(sh, hy))
        {
            Threads++;
            AddScore(sh.Owner, ThreadBonus);
            Events.Add(new BoardFx(BoardEvent.Thread, hx, hy, color, ThreadBonus, sh.Owner));
        }
        Match(c, idx, sh.Owner);
    }

    /// <summary>
    /// Did this shot pass through a gap: cross a part of some channel that its chain covers, on the way
    /// to a pearl further off? Only pearls behind the first row a shot meets count.
    /// </summary>
    private bool Threaded(Shot sh, float hitY)
    {
        var column = (int)MathF.Floor(sh.X);
        var start = sh.Owner == 0 ? 57.5f : 6.5f;
        foreach (var c in Chains)
        {
            if (c.Pearls.Count == 0) continue;
            var tail = c.Pearls[0].S;
            var head = c.Pearls[^1].S;
            foreach (var (s, y) in c.Track.CrossingsAt(column))
            {
                if (s <= tail || s >= head) continue;
                var between = sh.Vy < 0 ? y < start && y > hitY + 3 : y > start && y < hitY - 3;
                if (between) return true;
            }
        }
        return false;
    }

    private static (int A, int B) RunOf(List<Pearl> o, int k, int color)
    {
        int a = k, b = k;
        while (a > 0 && o[a - 1].Color == color && o[a].S - o[a - 1].S <= Gap + 0.6f) a--;
        while (b < o.Count - 1 && o[b + 1].Color == color && o[b + 1].S - o[b].S <= Gap + 0.6f) b++;
        return (a, b);
    }

    /// <summary>How many touching pearls of <paramref name="color"/> are already at index <paramref name="k"/>, for the bot.</summary>
    public static int RunLength(Chain c, int k, int color)
    {
        if (c.Pearls[k].Color != color) return 0;
        var (a, b) = RunOf(c.Pearls, k, color);
        return b - a + 1;
    }

    private int Match(Chain c, int k, int owner)
    {
        var o = c.Pearls;
        var (a, b) = RunOf(o, k, o[k].Color);
        var n = b - a + 1;
        if (n < 3) return 0;
        var gone = o.GetRange(a, n);
        o.RemoveRange(a, n);
        var mult = c.Combo + 1;
        BestCombo = Math.Max(BestCombo, mult);
        foreach (var g in gone)
        {
            var (x, y) = c.Track.At(g.S);
            Events.Add(new BoardFx(BoardEvent.Burst, x, y, g.Color, n, owner));
        }
        AddScore(owner, n * 10 * mult);
        var (mx, my) = c.Track.At(gone[n / 2].S);
        if (mult > 1) Events.Add(new BoardFx(BoardEvent.Combo, mx, my, gone[0].Color, mult, owner));
        if (Duel)
        {
            var rival = Chains[1 - owner];
            if (!rival.Sinking)
            {
                rival.Push += (n - 2) * Gap * 0.5f + (mult - 1) * Gap;
                rival.Surged++;
                Events.Add(new BoardFx(BoardEvent.Surge, 32, 32, gone[0].Color, n, owner));
            }
        }
        foreach (var g in gone)
            if (g.Power != Power.None)
                Trigger(g.Power, c, c.Track.At(g.S), owner);
        return n;
    }

    private void Trigger(Power power, Chain c, (float X, float Y) at, int owner)
    {
        Events.Add(new BoardFx(BoardEvent.Power, at.X, at.Y, (int)power, 0, owner));
        switch (power)
        {
            case Power.Ebb:
                c.Ebb = EbbTicks;
                break;
            case Power.Prism:
                Bells[Math.Min(owner, Bells.Length - 1)].Prism = true;
                break;
            case Power.Flare:
                var n = 0;
                foreach (var other in Chains)
                    for (var i = other.Pearls.Count - 1; i >= 0; i--)
                    {
                        if (other.Pearls[i].S < 0) continue;
                        var (x, y) = other.Track.At(other.Pearls[i].S);
                        if ((x - at.X) * (x - at.X) + (y - at.Y) * (y - at.Y) >= 7.5f * 7.5f) continue;
                        Events.Add(new BoardFx(BoardEvent.Burst, x, y, other.Pearls[i].Color, 0, owner));
                        other.Pearls.RemoveAt(i);
                        n++;
                    }
                AddScore(owner, n * 10);
                break;
        }
    }

    private void AddScore(int owner, int points) => Score[Math.Min(owner, Score.Length - 1)] += points;

    // ---------- Chains ----------

    private Pearl NewPearl(Chain c, float s)
    {
        var color = c.LastColor >= 0 && random.NextDouble() < 0.34 ? c.LastColor : random.Next(Colours);
        c.LastColor = color;
        var power = random.Next(PowerOdds) == 0 ? (Power)(1 + random.Next(3)) : Power.None;
        return new Pearl { S = s, Color = color, Power = power };
    }

    /// <summary>Moves one chain a tick. True when its head has reached the Maw.</summary>
    private bool StepChain(Chain c)
    {
        var o = c.Pearls;
        var length = c.Track.Length;
        if (c.Sinking)
        {
            foreach (var p in o) p.S += 1.8f;
            while (o.Count > 0 && o[^1].S >= length) o.RemoveAt(o.Count - 1);
            return false;
        }
        if (c.Left > 0 && (o.Count == 0 || o[0].S >= Gap))
        {
            o.Insert(0, NewPearl(c, o.Count > 0 ? o[0].S - Gap : 0));
            if (c.Left != int.MaxValue) c.Left--;
        }
        if (o.Count == 0) return false;
        if (c.Intro && (o[^1].S > length * (Duel ? 0.3f : 0.38f) || c.Left <= 0)) c.Intro = false;

        // The chain creeps, slower near the Maw; a surge adds to that; an ebb pulls the tail back.
        var advance = c.Intro ? RollSpeed : c.Speed * (o[^1].S / length > 0.85f ? 0.6f : 1);
        if (c.Push > 0)
        {
            var p = Math.Min(c.Push, 0.6f);
            advance += p;
            c.Push -= p;
        }
        if (c.Ebb > 0)
        {
            c.Ebb--;
            var j = 1;
            while (j < o.Count && o[j].S - o[j - 1].S <= Gap + 0.05f) j++;
            for (var k = 0; k < j; k++) o[k].S -= 0.35f;
        }
        else o[0].S += advance;
        for (var i = 1; i < o.Count; i++)
            if (o[i].S < o[i - 1].S + Gap)
                o[i].S = o[i - 1].S + Gap;

        // A gap whose two sides match draws the front part back to close it, and may burst again.
        for (var i = 1; i < o.Count; i++)
        {
            var gap = o[i].S - o[i - 1].S - Gap;
            if (gap <= 0.05f || o[i].Color != o[i - 1].Color) continue;
            var j = i + 1;
            while (j < o.Count && o[j].S - o[j - 1].S <= Gap + 0.05f) j++;
            var move = Math.Min(gap, 1.5f);
            for (var k = i; k < j; k++) o[k].S -= move;
            if (gap - move <= 0.05f)
            {
                c.Combo++;
                if (Match(c, i, c.LastOwner) == 0) c.Combo = 0;
            }
            break;
        }

        if (o.Count == 0) return false;
        c.Furthest = Math.Max(c.Furthest, c.Danger);
        return o[^1].S >= length;
    }
}
