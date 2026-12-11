namespace Slingwake.Bits;

public sealed partial class Arena
{
    /// <summary>The ship's own tether, latched to something, or null.</summary>
    public Rope? TetherOf(Ship s) => Ropes.FirstOrDefault(r => !r.Gone && r.Kind == RopeKind.Tether && r.Owner == s.Id && r.A == s);

    public Hook? HookOf(Ship s) => Hooks.FirstOrDefault(h => !h.Gone && h.Owner == s.Id && h.From == s);

    /// <summary>Someone else's rope has this ship.</summary>
    public bool HeldByOther(Ship s) => Ropes.Any(r => !r.Gone && r.B == s && r.Owner != s.Id);

    public bool Held(Body b) => Ropes.Any(r => !r.Gone && (r.A == b || r.B == b));

    /// <summary>Held on a player's tether or lash, so its own mind is switched off.</summary>
    private bool Restrained(Thing t) => Ropes.Any(r => !r.Gone && r.Kind != RopeKind.Reeler && (r.B == t || r.A == t));

    private void Touch(Body b, int by)
    {
        if (by < 0) return;
        b.TouchBy = by;
        b.TouchAt = Tick;
    }

    /// <summary>What a ship's hook can catch: anything hookable, and in two-ship modes the other ship or its pod.</summary>
    private IEnumerable<Body> Grabbable(Ship s)
    {
        foreach (var t in Things)
            if (t.Hookable)
                yield return t;
        if (Mode is ArenaMode.Coop or ArenaMode.Duel or ArenaMode.Tug)
            foreach (var o in Ships)
                if (o != s && (o.Alive || o.Pod > 0))
                    yield return o;
    }

    /// <summary>The best thing in the snap cone ahead of a ship, within reach.</summary>
    private Body? Pick(Ship s, IEnumerable<Body> from, float range)
    {
        Body? best = null;
        var bd = float.MaxValue;
        foreach (var o in from)
        {
            var d = Dist(o.X, o.Y, s.X, s.Y);
            if (d > range || d < 1.5f) continue;
            var da = MathF.Abs(AngleDiff(MathF.Atan2(o.Y - s.Y, o.X - s.X), s.Angle));
            if (da > HookCone) continue;
            // Prefer what's nearest the line you're pointing along.
            var score = d + da * 12;
            if (score < bd) (bd, best) = (score, o);
        }
        return best;
    }

    private void LaunchHook(Ship s)
    {
        if (TetherOf(s) != null || HookOf(s) != null) return;
        var target = Pick(s, Grabbable(s), s.HookRange);
        var a = target != null ? MathF.Atan2(target.Y - s.Y, target.X - s.X) : s.Angle;
        Hooks.Add(new Hook
        {
            X = s.X, Y = s.Y, Vx = MathF.Cos(a) * HookSpeed, Vy = MathF.Sin(a) * HookSpeed,
            Ticks = (int)(s.HookRange / HookSpeed) + 2, Kind = HookKind.Tether, From = s, Owner = s.Id,
        });
        Events.Add(new Fx { Kind = FxKind.HookOut, X = s.X, Y = s.Y, Owner = s.Id });
    }

    /// <summary>Green while holding something: a second hook that ties it to whatever it catches.</summary>
    private void TryLash(Ship s, Rope holding)
    {
        if (HookOf(s) != null || holding.B is not Thing tie) return;
        var target = Pick(s, Things.Where(t => t.Hookable && t != tie), s.HookRange);
        var a = target != null ? MathF.Atan2(target.Y - s.Y, target.X - s.X) : s.Angle;
        Hooks.Add(new Hook
        {
            X = s.X, Y = s.Y, Vx = MathF.Cos(a) * HookSpeed, Vy = MathF.Sin(a) * HookSpeed,
            Ticks = (int)(s.HookRange / HookSpeed) + 2, Kind = HookKind.Lash, From = s, Owner = s.Id, Tie = tie,
        });
        Events.Add(new Fx { Kind = FxKind.HookOut, X = s.X, Y = s.Y, Owner = s.Id, Value = 1 });
    }

    private void StepHooks()
    {
        foreach (var h in Hooks)
        {
            if (h.Gone) continue;
            var fromGone = h.From switch { Ship s => !s.Alive, Thing t => t.Dead, _ => true };
            if (fromGone || (h.Tie != null && h.Tie.Dead))
            {
                h.Gone = true;
                continue;
            }
            h.X += h.Vx;
            h.Y += h.Vy;
            if (--h.Ticks <= 0 || h.X < Min || h.X > Max || h.Y < Min || h.Y > Max || InHull(h.X, h.Y))
            {
                h.Gone = true;
                if (h.Owner >= 0) Events.Add(new Fx { Kind = FxKind.Miss, X = h.X, Y = h.Y, Owner = h.Owner });
                continue;
            }
            switch (h.Kind)
            {
                case HookKind.Tether:
                {
                    var s = (Ship)h.From;
                    var caught = Grabbable(s).FirstOrDefault(o => Dist(o.X, o.Y, h.X, h.Y) < o.R + 1.2f);
                    if (caught == null) break;
                    h.Gone = true;
                    var len = Math.Clamp(Dist(caught.X, caught.Y, s.X, s.Y), RopeMin, s.RopeMax);
                    Ropes.Add(new Rope { A = s, B = caught, Len = len, Kind = RopeKind.Tether, Owner = s.Id });
                    Touch(caught, s.Id);
                    if (caught is Thing { Kind: Kind.Mine } m) m.Arm = 0;
                    Events.Add(new Fx { Kind = FxKind.Latch, X = h.X, Y = h.Y, Owner = s.Id });
                    break;
                }
                case HookKind.Lash:
                {
                    var s = (Ship)h.From;
                    var caught = Things.FirstOrDefault(t => t.Hookable && t != h.Tie && Dist(t.X, t.Y, h.X, h.Y) < t.R + 1.2f);
                    if (caught == null) break;
                    h.Gone = true;
                    var tie = h.Tie!;
                    var len = Math.Clamp(Dist(caught.X, caught.Y, tie.X, tie.Y), 4, 14);
                    Ropes.Add(new Rope { A = tie, B = caught, Len = len, Kind = RopeKind.Lash, Owner = s.Id, Ticks = LashTicks });
                    Touch(caught, s.Id);
                    Touch(tie, s.Id);
                    if (caught.Kind == Kind.Mine) caught.Arm = 0;
                    Lashes++;
                    Events.Add(new Fx { Kind = FxKind.Lash, X = tie.X, Y = tie.Y, X2 = caught.X, Y2 = caught.Y, Owner = s.Id });
                    // Your own rope lets go, flinging the tie if it was moving: the pair tumbles on.
                    var mine = TetherOf(s);
                    if (mine != null && mine.B == tie) ReleaseTether(s);
                    break;
                }
                case HookKind.Reeler:
                {
                    var caught = Ships.FirstOrDefault(o => o.Alive && o.Inv <= 0 && o.Flung == 0 && Dist(o.X, o.Y, h.X, h.Y) < o.R + 1);
                    if (caught == null) break;
                    h.Gone = true;
                    var reeler = (Thing)h.From;
                    Ropes.Add(new Rope { A = reeler, B = caught, Len = Math.Min(16, Dist(reeler.X, reeler.Y, caught.X, caught.Y)), Kind = RopeKind.Reeler, Ticks = 300 });
                    Events.Add(new Fx { Kind = FxKind.Latch, X = h.X, Y = h.Y, Owner = -1, Value = caught.Id });
                    break;
                }
            }
        }
    }

    private void StepRopes()
    {
        foreach (var r in Ropes)
        {
            if (r.Gone) continue;
            if (Ended(r.A) || Ended(r.B))
            {
                r.Gone = true;
                continue;
            }
            switch (r.Kind)
            {
                case RopeKind.Tether:
                    var owner = (Ship)r.A;
                    if (owner.Reeling) r.Len = Math.Max(RopeMin, r.Len - owner.ReelRate);
                    Touch(r.B, owner.Id);
                    break;
                case RopeKind.Lash:
                    Touch(r.A, r.Owner);
                    Touch(r.B, r.Owner);
                    break;
                case RopeKind.Reeler:
                    r.Len = Math.Max(6, r.Len - 0.04f);
                    break;
            }
            if (--r.Ticks <= 0)
            {
                r.Gone = true;
                continue;
            }
            Constrain(r);

            if (IonClouds && Clouds.Any(c => SegDist(c.X, c.Y, r.A.X, r.A.Y, r.B.X, r.B.Y) < c.R * 0.8f))
            {
                r.Gone = true;
                var mid = ((r.A.X + r.B.X) / 2, (r.A.Y + r.B.Y) / 2);
                Events.Add(new Fx { Kind = FxKind.Cut, X = mid.Item1, Y = mid.Item2, Owner = r.Owner, Value = 1 });
                if (r.Kind == RopeKind.Tether) Release(r.B, r.Owner, (Ship)r.A);
                continue;
            }

            if (r.Kind == RopeKind.Tether)
            {
                var hot = r.B.InvMass > 0 && r.B.Speed >= FlingSpeed;
                if (hot && !r.Hot) Events.Add(new Fx { Kind = FxKind.Hot, X = r.B.X, Y = r.B.Y, Owner = r.Owner });
                r.Hot = hot;
                if (Tick % 6 == 0)
                    Events.Add(new Fx { Kind = FxKind.Swing, X = r.B.X, Y = r.B.Y, Owner = r.Owner, Value = (int)(MathF.Max(r.A.Speed, r.B.Speed) * 100) });
                // Co-op: reel your partner's pod in to bring them back.
                if (r.B is Ship { Pod: > 0 } pod && Dist(pod.X, pod.Y, r.A.X, r.A.Y) < RopeMin + 1)
                {
                    pod.Pod = 0;
                    pod.Inv = SpawnInv;
                    pod.Shield = pod.ShieldMax;
                    pod.Vx = r.A.Vx;
                    pod.Vy = r.A.Vy;
                    r.Gone = true;
                    Events.Add(new Fx { Kind = FxKind.Saved, X = pod.X, Y = pod.Y, Owner = pod.Id, Value = r.Owner });
                    continue;
                }
            }

            // A taut rope between two ships (co-op) or a lash cuts through small foes it sweeps across.
            var cutter = r.Kind == RopeKind.Tether && r.B is Ship { Alive: true } && Mode == ArenaMode.Coop || r.Kind == RopeKind.Lash;
            if (cutter && r.Taut)
                foreach (var t in Things)
                {
                    if (!t.Active || !t.Cuttable || t == r.A || t == r.B) continue;
                    if (r.Kind == RopeKind.Lash && t.Kind != Kind.Drone) continue;
                    if (SegDist(t.X, t.Y, r.A.X, r.A.Y, r.B.X, r.B.Y) > t.R + 0.6f) continue;
                    Clotheslines++;
                    Events.Add(new Fx { Kind = FxKind.Clothesline, X = t.X, Y = t.Y, Owner = r.Owner });
                    Damage(t, 99, r.Owner, How.Sling);
                }
        }
    }

    private static bool Ended(Body b) => b switch
    {
        Ship s => s.Out || s.Dead > 0,
        Thing t => t.Dead,
        _ => true,
    };

    /// <summary>A rope: slack when the ends are close, an unstretchable line at full length.</summary>
    private static void Constrain(Rope r)
    {
        var (a, b) = (r.A, r.B);
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var d = MathF.Sqrt(dx * dx + dy * dy);
        if (d <= r.Len || d < 0.0001f) return;
        var sum = a.InvMass + b.InvMass;
        if (sum <= 0) return;
        var nx = dx / d;
        var ny = dy / d;
        var excess = d - r.Len;
        a.X += nx * excess * a.InvMass / sum;
        a.Y += ny * excess * a.InvMass / sum;
        b.X -= nx * excess * b.InvMass / sum;
        b.Y -= ny * excess * b.InvMass / sum;
        var vr = (b.Vx - a.Vx) * nx + (b.Vy - a.Vy) * ny;
        if (vr <= 0) return;
        var j = vr / sum;
        a.Vx += nx * j * a.InvMass;
        a.Vy += ny * j * a.InvMass;
        b.Vx -= nx * j * b.InvMass;
        b.Vy -= ny * j * b.InvMass;
    }

    /// <summary>Blue let go: the tether drops, and whatever was on it flies on.</summary>
    private void ReleaseTether(Ship s)
    {
        foreach (var h in Hooks)
            if (h.Owner == s.Id && h.From == s && h.Kind == HookKind.Tether)
                h.Gone = true;
        var r = TetherOf(s);
        if (r == null) return;
        r.Gone = true;
        Release(r.B, s.Id, s);
    }

    private void Release(Body b, int by, Ship thrower)
    {
        if (b.InvMass <= 0)
        {
            // Let go of a post mid-swing and you keep the speed for a moment.
            if (thrower.Speed > MaxSpeed) thrower.Overspeed = 90;
            Events.Add(new Fx { Kind = FxKind.Fling, X = thrower.X, Y = thrower.Y, Owner = by, Value = -1 });
            return;
        }
        if (b.Speed < FlingSpeed) return;
        b.Flung = FlungTicks;
        b.FlungBy = by;
        Touch(b, by);
        Steer(b, by);
        Flings++;
        Events.Add(new Fx { Kind = FxKind.Fling, X = b.X, Y = b.Y, Owner = by, Value = (int)(b.Speed * 100) });
    }

    /// <summary>
    /// A throw lands a frame late as easily as on time, so it bends up to about 10° onto the nearest
    /// target along its path.
    /// </summary>
    private void Steer(Body b, int by)
    {
        var speed = b.Speed;
        var heading = MathF.Atan2(b.Vy, b.Vx);
        var best = SteerAngle;
        float? turn = null;
        foreach (var (x, y) in Targets(b, by))
        {
            var d = Dist(x, y, b.X, b.Y);
            if (d < 3 || d > SteerRange) continue;
            var da = AngleDiff(MathF.Atan2(y - b.Y, x - b.X), heading);
            if (MathF.Abs(da) < MathF.Abs(best)) (best, turn) = (da, da);
        }
        if (turn == null) return;
        var a = heading + turn.Value;
        b.Vx = MathF.Cos(a) * speed;
        b.Vy = MathF.Sin(a) * speed;
    }

    /// <summary>What a throw by player <paramref name="by"/> is worth bending toward.</summary>
    public IEnumerable<(float X, float Y)> Targets(Body thrown, int by)
    {
        if (Mode == ArenaMode.Tug)
        {
            if (thrown is Thing { Kind: Kind.Core }) yield return (thrown.X, by == 0 ? Min : Max);
            yield break;
        }
        if (Versus)
        {
            var rival = Ships[1 - by];
            if (rival.Alive && thrown != rival) yield return (rival.X, rival.Y);
            yield break;
        }
        foreach (var t in Things)
            if (t.Active && t.IsFoe && t != thrown && !(t.Kind == Kind.Hunter && Twins is { Linked: true }))
                yield return (t.X, t.Y);
        if (Anchor != null)
        {
            if (Anchor.Open) yield return (Anchor.X, Anchor.Y);
            else
                for (var i = 0; i < 3; i++)
                    if (Anchor.Vents[i] > 0)
                        yield return Anchor.Vent(i);
        }
        if (Maw != null) yield return (Maw.X, Maw.Y);
        if (Twins is { Linked: true } tw) yield return ((tw.A.X + tw.B.X) / 2, (tw.A.Y + tw.B.Y) / 2);
    }

    /// <summary>A held ship's cut finishes: every rope on it that isn't its own lets go.</summary>
    private void CutRopesOn(Ship s)
    {
        foreach (var r in Ropes)
        {
            if (r.Gone || r.Owner == s.Id || (r.A != s && r.B != s)) continue;
            r.Gone = true;
            Events.Add(new Fx { Kind = FxKind.Cut, X = s.X, Y = s.Y, Owner = s.Id });
        }
    }

    /// <summary>Removes every rope and hook that touches a body (it died, or the room changed).</summary>
    private void DropRopes(Body b)
    {
        foreach (var r in Ropes)
            if (r.A == b || r.B == b)
                r.Gone = true;
        foreach (var h in Hooks)
            if (h.From == b || h.Tie == b)
                h.Gone = true;
    }

    /// <summary>Red with a full scrap meter: whatever you're holding explodes, or a ring bursts round you.</summary>
    private void Overload(Ship s)
    {
        s.Scrap = 0;
        var r = TetherOf(s);
        if (r?.B is Thing t && t.Kind != Kind.Post)
        {
            r.Gone = true;
            Events.Add(new Fx { Kind = FxKind.Overload, X = s.X, Y = s.Y, X2 = t.X, Y2 = t.Y, Owner = s.Id });
            AddBlast(t.X, t.Y, 13, s.Id);
            if (t.Kind is Kind.Junk or Kind.Core)
            {
                if (t.Kind == Kind.Junk) t.Dead = true;
            }
            else if (t.Kind == Kind.Mine) Detonate(t, s.Id, false);
            else Damage(t, 99, s.Id, How.Sling);
            return;
        }
        Events.Add(new Fx { Kind = FxKind.Overload, X = s.X, Y = s.Y, X2 = s.X, Y2 = s.Y, Owner = s.Id });
        AddBlast(s.X, s.Y, 10, s.Id);
    }
}
