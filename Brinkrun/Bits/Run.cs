namespace Brinkrun.Bits;

/// <summary>One tick's controls: presses since the last tick (each counts once).</summary>
public struct RunInput
{
    public bool Left, Right, Jump, Slide, Flare;
}

public enum RunEvent { Lane, Jump, Slide, Spark, Gem, Perfect, Turn, Stumble, Crash, Smash, Gate, OneUp, Flare, Bolt, Respawn, Out }

/// <summary>
/// One runner on their own copy of the route. Stick left/right changes lane; within the last
/// <see cref="Segment.Window"/> metres before a corner it turns instead, and the turn waits for the
/// corner. Jumping clears gaps, sliding clears pipes. Boxes hit head-on, pipes, gaps and missed
/// corners cost a life. Clipping a box from the side, steam and lightning are stumbles: the first
/// lets the blackout close in for seven seconds, and a second one in that time costs a life.
/// Corners turned in the last <see cref="Segment.Perfect"/> metres raise the multiplier to x5.
/// </summary>
public sealed class Run
{
    public const float Gravity = 24, JumpSpeed = 7.8f, LateralSpeed = 13, CamBack = 5.2f;
    public const int SlideTicks = 40, MeterFull = 30, FlareTicks = 200, DyingTicks = 70, CoverTicks = 150, HeatTicks = 420;

    /// <summary>In a race a life lost only costs the pause; there's no running out.</summary>
    private readonly bool endless;

    public Segment Seg;
    public float S, U, Y, Vy, V = 9, Dist, Heat;
    public int Lane, PrevLane, SlideLeft, TurnQueued, TurnQuality, Cover, FlareLeft, StumbleLeft, DyingLeft;
    public bool SlideQueued, Falling, Out;
    public int Combo = 1, Sparks, Meter, Lives = 3, District, DistrictSparks, Relit, NextLife = 10000;
    public bool DistrictHit;
    public double Score;
    public string Cause = "";
    /// <summary>The last gate's tally: sparks, their bonus, and the no-hit bonus.</summary>
    public (int Sparks, int SparkBonus, int Clean, int District) LastGate;
    public readonly List<RunEvent> Events = new();

    // The camera, which trails the runner and swings round after them at each corner.
    public float CamX, CamZ, CamYaw, CamCos = 1, CamSin, CamOx, CamOz;

    public Run(uint seed, bool endless = false)
    {
        this.endless = endless;
        Seg = Segment.Start(seed);
        Seg.Ensure(160);
        UpdateCamera();
        CamX -= CamOx;
        CamZ -= CamOz;
    }

    public bool Protected => Cover > 0 || FlareLeft > 0;
    public bool Dying => DyingLeft > 0;
    public bool OnGround => Y <= 0 && Vy == 0 && !Falling;
    public bool FlareReady => Meter >= MeterFull && FlareLeft == 0;
    public int FinalScore => (int)Score;

    public void Tick(int tick, RunInput input)
    {
        Events.Clear();
        if (Out) return;
        if (DyingLeft > 0)
        {
            if (--DyingLeft == 0) Respawn();
            return;
        }
        var g = Seg;
        var v = Segment.SpeedAt(g.GDist + S);
        if (FlareLeft > 0) v *= 1.35f;
        if (StumbleLeft > 0)
        {
            v *= 0.8f;
            StumbleLeft--;
        }
        V = v;
        var onBeam = g.HalfAt(S) < Segment.Half;
        var inWindow = g.Opts.Length > 0 && S > g.Len - Segment.Window && !Falling;

        if (input.Left || input.Right)
        {
            var sign = input.Left ? -1 : 1;
            if (inWindow && g.Opts.Contains(sign))
            {
                if (TurnQueued == 0)
                {
                    TurnQueued = sign;
                    TurnQuality = S >= g.Len - Segment.Perfect ? 2 : 1;
                }
            }
            else if (!onBeam && !Falling)
            {
                var next = Math.Clamp(Lane + sign, -1, 1);
                if (next != Lane)
                {
                    PrevLane = Lane;
                    Lane = next;
                    Events.Add(RunEvent.Lane);
                }
            }
        }
        if (input.Jump && OnGround)
        {
            Vy = JumpSpeed;
            SlideLeft = 0;
            Events.Add(RunEvent.Jump);
        }
        if (input.Slide && !Falling)
        {
            if (Y > 0)
            {
                Vy = MathF.Min(Vy, -14);
                SlideQueued = true;
            }
            else
            {
                SlideLeft = SlideTicks;
                Events.Add(RunEvent.Slide);
            }
        }
        if (input.Flare && FlareReady)
        {
            FlareLeft = FlareTicks;
            Meter = 0;
            Heat = 0;
            Events.Add(RunEvent.Flare);
        }
        // A flare, or the cover after a respawn, takes the corners for you.
        if (Protected && inWindow && TurnQueued == 0)
        {
            TurnQueued = g.Opts[0];
            TurnQuality = 0;
        }

        var ps = S;
        var pu = U;
        U += Math.Clamp(Lane * Segment.Lane - U, -LateralSpeed / 60, LateralSpeed / 60);
        S += v / 60;
        Dist += v / 60;
        Score += v / 60 * Combo;
        if (SlideLeft > 0) SlideLeft--;
        if (Cover > 0) Cover--;
        if (FlareLeft > 0) FlareLeft--;
        if (Heat > 0) Heat = MathF.Max(0, Heat - 1f / HeatTicks);

        var ground = g.HasGround(S, U) || Protected && S <= g.Len + Segment.Half;
        if (Y > 0 || Vy != 0 || !ground || Falling)
        {
            Vy -= Gravity / 60;
            Y += Vy / 60;
            if (Y <= 0 && !Falling)
            {
                if (ground)
                {
                    Y = 0;
                    Vy = 0;
                    if (SlideQueued)
                    {
                        SlideLeft = SlideTicks;
                        SlideQueued = false;
                    }
                }
                else if (Y < -0.3f) Falling = true;
            }
        }
        if (Falling && Y < -3)
        {
            LoseLife("FELL");
            return;
        }
        if (TurnQueued != 0 && S >= g.Len) DoTurn();

        if (CheckItems(tick, ps, pu)) return;
        if (Score >= NextLife)
        {
            NextLife += 10000;
            if (!endless && Lives < 5)
            {
                Lives++;
                Events.Add(RunEvent.OneUp);
            }
        }
        Seg.Ensure(160);
        UpdateCamera();
    }

    /// <summary>Pickups, hazards, gates and lightning on the current segment. True if a life was lost.</summary>
    private bool CheckItems(int tick, float ps, float pu)
    {
        var standH = SlideLeft > 0 ? 0.7f : 1.7f;
        foreach (var it in Seg.Items)
        {
            var d = it.S - S;
            if (it.Kind == ItemKind.Bolt && it.Struck < 0 && d < V * 0.85f + 2)
            {
                it.Struck = tick;
                Events.Add(RunEvent.Bolt);
            }
            if (d is > 3 or < -3) continue;
            var lat = MathF.Abs(U - it.Lane * Segment.Lane);
            switch (it.Kind)
            {
                case ItemKind.Spark or ItemKind.Gem:
                {
                    var reach = FlareLeft > 0 ? 3 : 0.8f;
                    var mid = Y + (SlideLeft > 0 ? 0.35f : 0.85f);
                    if (!it.Got && lat < reach && MathF.Abs(d) < 0.7f + V / 60 && MathF.Abs(mid - it.H) < (FlareLeft > 0 ? 3 : 1))
                    {
                        it.Got = true;
                        var n = it.Kind == ItemKind.Gem ? 10 : 1;
                        Sparks += n;
                        DistrictSparks += n;
                        Meter = Math.Min(MeterFull, Meter + n);
                        Score += 10 * n * Combo;
                        Events.Add(it.Kind == ItemKind.Gem ? RunEvent.Gem : RunEvent.Spark);
                    }
                    break;
                }
                case ItemKind.Gate:
                    if (ps < it.S && S >= it.S) PassGate();
                    break;
                case ItemKind.Block when !it.Smashed:
                    if (S >= it.S && S <= it.S + it.Len && lat < 1.0f && Y < 1.3f)
                    {
                        if (FlareLeft > 0)
                        {
                            Smash(it);
                            break;
                        }
                        if (Protected) break;
                        if (ps < it.S || MathF.Abs(pu - it.Lane * Segment.Lane) < 1.0f)
                        {
                            LoseLife("CRASH");
                            return true;
                        }
                        Lane = PrevLane;
                        if (Stumble("CLIPPED")) return true;
                    }
                    break;
                case ItemKind.Pipe when !it.Smashed:
                    if (ps < it.S + 0.45f && S >= it.S && Y + standH > 1.15f)
                    {
                        if (FlareLeft > 0)
                        {
                            Smash(it);
                            break;
                        }
                        if (Protected) break;
                        LoseLife("BONK");
                        return true;
                    }
                    break;
                case ItemKind.Vent:
                    if (!it.Hit && Segment.VentState(it, tick) == 2 && lat < 0.95f && S >= it.S && S <= it.S + it.Len && Y < 1.8f)
                    {
                        it.Hit = true;
                        if (Stumble("SCALDED")) return true;
                    }
                    break;
                case ItemKind.Bolt:
                    if (!it.Hit && it.Struck >= 0 && lat < 0.95f && MathF.Abs(d) < 0.7f)
                    {
                        it.Hit = true;
                        if (Stumble("ZAPPED")) return true;
                    }
                    break;
            }
        }
        return false;
    }

    private void Smash(Item it)
    {
        it.Smashed = true;
        Score += 50;
        Events.Add(RunEvent.Smash);
    }

    /// <summary>True if this stumble was the second, and cost a life.</summary>
    private bool Stumble(string why)
    {
        if (Protected) return false;
        if (Heat > 0)
        {
            LoseLife("CAUGHT");
            return true;
        }
        Heat = 1;
        Combo = 1;
        StumbleLeft = 30;
        DistrictHit = true;
        Cause = why;
        Events.Add(RunEvent.Stumble);
        return false;
    }

    private void LoseLife(string why)
    {
        if (!endless) Lives--;
        Combo = 1;
        DistrictHit = true;
        Heat = 0;
        FlareLeft = 0;
        Cause = why;
        DyingLeft = DyingTicks;
        Events.Add(RunEvent.Crash);
    }

    private void Respawn()
    {
        if (Lives < 0)
        {
            Out = true;
            Events.Add(RunEvent.Out);
            return;
        }
        Falling = false;
        Y = Vy = 0;
        SlideLeft = 0;
        SlideQueued = false;
        Cover = CoverTicks;
        Lane = PrevLane = 0;
        U = 0;
        StumbleLeft = 0;
        // Missed the corner: start again just round it.
        if (Seg.Opts.Length > 0 && S > Seg.Len + Segment.Half - 1)
        {
            S = Seg.Len;
            TurnQueued = Seg.Opts[0];
            TurnQuality = 0;
            DoTurn();
            S = Segment.Half + 0.5f;
        }
        Events.Add(RunEvent.Respawn);
    }

    private void DoTurn()
    {
        var g = Seg;
        var sign = TurnQueued;
        var kid = g.KidFor(sign);
        var e = S - g.Len;
        var (oldX, oldZ) = (CamX, CamZ);
        // Keep the runner where they are in the world, in the new segment's frame.
        S = sign > 0 ? U : -U;
        U = sign > 0 ? -e : e;
        Lane = PrevLane = 0;
        g.Kids = new List<(int, Segment)> { (sign, kid) };
        if (g.Parent != null) g.Parent = null;
        Seg = kid;
        PlaceCamera();
        CamOx = oldX - CamX;
        CamOz = oldZ - CamZ;
        CamX = oldX;
        CamZ = oldZ;
        if (TurnQuality == 2)
        {
            Combo = Math.Min(5, Combo + 1);
            Score += 100 * Combo;
            Events.Add(RunEvent.Perfect);
        }
        else if (TurnQuality == 1)
        {
            Score += 25;
            Events.Add(RunEvent.Turn);
        }
        TurnQueued = 0;
    }

    private void PassGate()
    {
        var sparkBonus = DistrictSparks * 5;
        var clean = DistrictHit ? 0 : 1000;
        Score += sparkBonus + clean;
        LastGate = (DistrictSparks, sparkBonus, clean, District);
        Relit++;
        District++;
        DistrictSparks = 0;
        DistrictHit = false;
        Events.Add(RunEvent.Gate);
    }

    private void PlaceCamera()
    {
        var (bx, bz) = Seg.World(S, U * 0.45f);
        CamX = bx - MathF.Sin(CamYaw) * CamBack;
        CamZ = bz - MathF.Cos(CamYaw) * CamBack;
    }

    private void UpdateCamera()
    {
        var target = Seg.Dir * MathF.PI / 2;
        var diff = target - CamYaw;
        while (diff > MathF.PI) diff -= 2 * MathF.PI;
        while (diff < -MathF.PI) diff += 2 * MathF.PI;
        CamYaw += diff * 0.16f;
        CamOx *= 0.84f;
        CamOz *= 0.84f;
        PlaceCamera();
        CamX += CamOx;
        CamZ += CamOz;
        CamCos = MathF.Cos(CamYaw);
        CamSin = MathF.Sin(CamYaw);
    }
}
