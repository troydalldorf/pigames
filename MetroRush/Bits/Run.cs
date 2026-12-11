namespace MetroRush.Bits;

public enum Kind { Train, Hurdle, Gate, Post, Coin }

/// <summary>Something on the track. S0 is its near end in metres along the line; it runs Len metres on.</summary>
public sealed class Thing
{
    public Kind K;
    public int Lane;
    public float S0, Len, W, Y0, Y1, Xo, Y;
    /// <summary>Metres per second towards the runner (0 = parked).</summary>
    public float V;
    public bool Got, Hit;
    public float PrevRel = float.NaN;
    /// <summary>The autopilot's dice for this thing: -1 not rolled yet, 0 reacts, 1 fumbles it.</summary>
    public int AiMiss = -1;
    public bool Oncoming => V > 0;
    public bool Blocks => K is Kind.Train or Kind.Hurdle or Kind.Gate;
}

public enum RunEvent { Lane, Jump, Land, Slide, Coin, Near, Crash, Out, Horn, Section }

public struct RunInput
{
    public bool Left, Right, Jump, Slide;
}

/// <summary>
/// The rules of an endless Metro Rush run, in metres and seconds. Three lanes; rows of trains,
/// hurdles (jump), gates (slide) and coin lines are generated ahead, always leaving at least one lane
/// without a train. About a third of the trains drive at you. A hit costs a life and slows you down;
/// three hits and the run is over. Coins in a row raise a multiplier up to x5, and leaving a lane
/// just as a train passes through it pays a near-miss bonus.
/// </summary>
public sealed class Run
{
    public const float LaneWidth = 1.25f, JumpTime = 0.7f, SlideTime = 0.7f, MaxSpeed = 22, StartSpeed = 11;
    public const int StartLives = 3, NearBonus = 40, CoinValue = 10;

    private readonly Random rng;
    private readonly int[] reserve = new int[3];
    private float nextRow;
    private float chainTime;
    private int lastRowTrains;
    private bool lastRowMiddle;

    public readonly List<Thing> Things = new();
    public readonly List<RunEvent> Events = new();
    public float Dist, Speed = StartSpeed, SpeedMul = 1, X, Time, JumpT, SlideT, Invulnerable, LastMoveTime = -9;
    public int Lane, LastLane, Lives = StartLives, Bonus, Chain, Mult = 1, Coins, NearMisses, Crashes;
    /// <summary>Lane of the last coin taken, its height, and which side the last near miss passed on.</summary>
    public int CoinLane, NearSide;
    public float CoinY;
    public int Section;

    public Run(int seed)
    {
        rng = new Random(seed);
        nextRow = 55;
        Section = Track.TypeAt(Dist);
    }

    public bool Out => Lives <= 0;
    public int Score => (int)Dist + Bonus;
    public float Lift => JumpT > 0 ? 1.3f * MathF.Sin(MathF.PI * (1 - JumpT / JumpTime)) : 0;
    public bool Sliding => SlideT > 0;
    public bool Jumping => JumpT > 0;

    public void Tick(float dt, RunInput input)
    {
        Events.Clear();
        if (Out) return;
        Time += dt;
        if (input.Left) SetLane(Lane - 1);
        if (input.Right) SetLane(Lane + 1);
        // Jump and slide each cancel the other, so a late call always works.
        if (input.Jump && JumpT <= 0)
        {
            SlideT = 0;
            JumpT = JumpTime;
            Events.Add(RunEvent.Jump);
        }
        if (input.Slide && SlideT <= 0)
        {
            JumpT = 0;
            SlideT = SlideTime;
            Events.Add(RunEvent.Slide);
        }

        SpeedMul = MathF.Min(1, SpeedMul + dt * 0.22f);
        Speed = MathF.Min(MaxSpeed, StartSpeed + Dist / 150) * SpeedMul;
        var prev = Dist;
        Dist += Speed * dt;
        var dx = Lane * LaneWidth - X;
        X += MathF.Sign(dx) * MathF.Min(MathF.Abs(dx), dt * 9);
        if (JumpT > 0 && (JumpT -= dt) <= 0)
        {
            JumpT = 0;
            Events.Add(RunEvent.Land);
        }
        if (SlideT > 0) SlideT = MathF.Max(0, SlideT - dt);
        Invulnerable = MathF.Max(0, Invulnerable - dt);
        chainTime -= dt;
        if (chainTime <= 0)
        {
            Chain = 0;
            Mult = 1;
        }
        var section = Track.TypeAt(Dist);
        if (section != Section)
        {
            Section = section;
            Events.Add(RunEvent.Section);
        }

        while (nextRow < Dist + 170)
        {
            GenRow(nextRow);
            // At least 17 m apart: a 12 m train leaves a few metres to change lane even at top speed.
            nextRow += MathF.Max(17, 25 - Speed * 0.4f);
        }

        float lift = Lift, top = SlideT > 0 ? 0.75f : 1.65f;
        foreach (var o in Things)
        {
            if (o.V > 0)
            {
                var before = o.S0 - Dist;
                o.S0 -= o.V * dt;
                if (before > 70 && o.S0 - Dist <= 70) Events.Add(RunEvent.Horn);
            }
            var near = MathF.Abs(o.Lane * LaneWidth + o.Xo - X);
            if (o.K == Kind.Coin)
            {
                if (!o.Got && near < 0.65f && o.S0 <= Dist && o.S0 > prev - 0.01f && o.Y > lift - 0.2f && o.Y < lift + top + 0.2f)
                {
                    o.Got = true;
                    Coins++;
                    Chain++;
                    chainTime = 1.4f;
                    Mult = Math.Min(5, 1 + Chain / 8);
                    Bonus += CoinValue * Mult;
                    CoinLane = o.Lane;
                    CoinY = o.Y;
                    Events.Add(RunEvent.Coin);
                }
                continue;
            }
            if (o.Hit || Invulnerable > 0)
            {
                o.PrevRel = o.S0 - Dist;
                continue;
            }
            if (o.K == Kind.Train)
            {
                var rel = o.S0 - Dist;
                if (near < 0.75f && Dist >= o.S0 - 0.1f && Dist <= o.S0 + o.Len) Crash(o);
                else if (o.PrevRel > 0 && rel <= 0 && o.Lane == LastLane && Time - LastMoveTime < 0.5f)
                {
                    Bonus += NearBonus;
                    NearMisses++;
                    var side = MathF.Sign(o.Lane * LaneWidth - X);
                    NearSide = side == 0 ? 1 : side;
                    Events.Add(RunEvent.Near);
                }
                o.PrevRel = rel;
            }
            else if (o.K is Kind.Hurdle or Kind.Gate && near < 0.7f && prev < o.S0 + o.Len && Dist >= o.S0)
            {
                if (o.K == Kind.Hurdle && lift < 0.75f) Crash(o);
                else if (o.K == Kind.Gate && SlideT <= 0) Crash(o);
            }
        }
        Things.RemoveAll(o => o.S0 + o.Len < Dist - 8);
    }

    private void SetLane(int lane)
    {
        lane = Math.Clamp(lane, -1, 1);
        if (lane == Lane) return;
        LastLane = Lane;
        LastMoveTime = Time;
        Lane = lane;
        Events.Add(RunEvent.Lane);
    }

    private void Crash(Thing o)
    {
        o.Hit = true;
        Lives--;
        Crashes++;
        Invulnerable = 1.8f;
        SpeedMul = 0.55f;
        Chain = 0;
        Mult = 1;
        Events.Add(Lives > 0 ? RunEvent.Crash : RunEvent.Out);
        if (o.K != Kind.Train) return;
        // Knocked out of a train's lane into the nearest one that is clear.
        foreach (var l in new[] { Lane - 1, Lane + 1, Lane - 2, Lane + 2 })
        {
            if (l < -1 || l > 1) continue;
            if (Things.Any(t => t.K == Kind.Train && t.Lane == l && t.S0 < Dist + 16 && t.S0 + t.Len > Dist - 1)) continue;
            Lane = l;
            break;
        }
    }

    private void GenRow(float s)
    {
        Span<char> c = stackalloc char[3];
        for (var l = 0; l < 3; l++)
        {
            if (reserve[l] > 0)
            {
                reserve[l]--;
                c[l] = rng.NextDouble() < 0.4 ? 'o' : '.';
                continue;
            }
            var r = rng.NextDouble();
            c[l] = r < 0.32 ? 'T' : r < 0.45 ? 'B' : r < 0.56 ? 'G' : r < 0.86 ? 'o' : '.';
        }
        // Never three trains in a row, and never two rows of two in succession: there is always a
        // lane open, and always time to reach it from wherever the last row left you.
        var count = (c[0] == 'T' ? 1 : 0) + (c[1] == 'T' ? 1 : 0) + (c[2] == 'T' ? 1 : 0);
        // A middle-lane train splits the track in two, so the row after it gets at most one train too.
        var limit = lastRowTrains >= 2 || lastRowMiddle ? 1 : 2;
        while (count > limit)
        {
            var l = rng.Next(3);
            if (c[l] != 'T') continue;
            c[l] = rng.NextDouble() < 0.5 ? 'o' : '.';
            count--;
        }
        lastRowTrains = count;
        lastRowMiddle = c[1] == 'T';
        for (var l = 0; l < 3; l++)
        {
            var lane = l - 1;
            switch (c[l])
            {
                case 'T':
                    var oncoming = rng.NextDouble() < 0.32;
                    var v = oncoming ? 8f : 0f;
                    // An oncoming train starts far enough out to reach this row just as the runner does.
                    Things.Add(new Thing { K = Kind.Train, Lane = lane, S0 = s + v * (s - Dist) / Speed, Len = 12, W = 1.15f, Y0 = 0.12f, Y1 = 2.75f, V = v });
                    if (oncoming) reserve[l] = 6;
                    break;
                case 'B':
                    Things.Add(new Thing { K = Kind.Hurdle, Lane = lane, S0 = s, Len = 0.3f, W = 1.05f, Y0 = 0, Y1 = 0.85f });
                    Things.Add(new Thing { K = Kind.Coin, Lane = lane, S0 = s - 3, Y = 1.0f });
                    Things.Add(new Thing { K = Kind.Coin, Lane = lane, S0 = s, Y = 1.75f });
                    Things.Add(new Thing { K = Kind.Coin, Lane = lane, S0 = s + 3, Y = 1.0f });
                    break;
                case 'G':
                    Things.Add(new Thing { K = Kind.Gate, Lane = lane, S0 = s, Len = 0.3f, W = 1.2f, Y0 = 1.0f, Y1 = 1.5f });
                    Things.Add(new Thing { K = Kind.Post, Lane = lane, Xo = -0.58f, S0 = s, Len = 0.12f, W = 0.09f, Y0 = 0, Y1 = 1.0f });
                    Things.Add(new Thing { K = Kind.Post, Lane = lane, Xo = 0.58f, S0 = s, Len = 0.12f, W = 0.09f, Y0 = 0, Y1 = 1.0f });
                    Things.Add(new Thing { K = Kind.Coin, Lane = lane, S0 = s, Y = 0.45f });
                    break;
                case 'o':
                    for (var i = 0; i < 5; i++) Things.Add(new Thing { K = Kind.Coin, Lane = lane, S0 = s - 5 + i * 2.5f, Y = 0.6f });
                    break;
            }
        }
    }
}
