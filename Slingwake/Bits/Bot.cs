namespace Slingwake.Bits;

/// <summary>
/// A computer pilot, for the sim, the modes' tests and the CPU seat. It shoots the nearest foe,
/// hooks mines and heavy things, swings them and lets go when the arc lines up with a target,
/// rescues its partner's pod, cuts ropes that hold it, and plays Tug and Hot Mine.
/// <paramref name="blunderRate"/> makes it hesitate and mis-aim now and then, like a person.
/// </summary>
public sealed class Bot
{
    private readonly Random random;
    private readonly float blunderRate;
    private bool blue, wantLash;
    private int tugLosing, blueTicks, swing, swingDir = 1, dither, wobble, wobbleTicks, lashCool, partnerSling;

    public Bot(Random random, float blunderRate = 0)
    {
        this.random = random;
        this.blunderRate = blunderRate;
    }

    public ShipInput Decide(Arena f, int id)
    {
        var s = f.Ships[id];
        var input = new ShipInput();
        if (!s.Alive)
        {
            blue = false;
            swing = 0;
            return input;
        }
        if (lashCool > 0) lashCool--;
        if (dither > 0)
        {
            dither--;
            input.Hook = blue;
            return input;
        }
        if (blunderRate > 0 && random.NextDouble() < blunderRate / 60) dither = 10 + random.Next(25);
        if (blunderRate > 0 && --wobbleTicks <= 0)
        {
            wobbleTicks = 20 + random.Next(30);
            wobble = random.NextDouble() < blunderRate * 4 ? random.Next(2) * 2 - 1 : 0;
        }

        var tether = f.TetherOf(s);
        var hook = f.HookOf(s);
        if (blue) blueTicks++;
        else blueTicks = 0;
        // A hook that missed: let go of Blue so the next press throws a fresh one.
        if (blue && tether == null && hook == null && blueTicks > 4) blue = false;

        if (f.Mode == ArenaMode.HotMine) return HotMine(f, s, tether, input);

        // Held by someone else's rope: cut it.
        if (f.HeldByOther(s) && tether == null && s.Cut == 0)
        {
            input.Hook = !blue;
            blue = input.Hook;
            input.Thrust = true;
            return input;
        }

        if (tether != null) return Swing(f, s, tether, input);
        swing = 0;
        if (hook != null)
        {
            input.Hook = true;
            return input;
        }
        return Roam(f, s, input);
    }

    // ---------- Holding something ----------

    private ShipInput Swing(Arena f, Ship s, Rope r, ShipInput input)
    {
        swing++;
        input.Hook = blue = true;
        var o = r.B;

        // A partner's pod: reel it straight in.
        if (o is Ship { Pod: > 0 })
        {
            input.Turn = TurnTo(s, Heading(o.X - s.X, o.Y - s.Y));
            input.Reel = true;
            return input;
        }
        // A post: swing round it a little, then let go flying.
        if (o is Thing { Kind: Kind.Post })
        {
            Orbit(s, r, ref input);
            if (swing > 50 && s.Speed > Arena.MaxSpeed) Let(ref input);
            if (swing > 90) Let(ref input);
            return input;
        }

        // Something closing in before the swing has built up: drop it and get clear.
        if (swing < 40 || o.Speed < Arena.FlingSpeed)
            if (Threatened(f, s, o))
            {
                Let(ref input);
                return input;
            }
        var target = FlingTarget(f, s, o);
        Orbit(s, r, ref input);
        // Never let a swing carry you into the Maw's mouth: break off and burn away.
        if (f.Maw is { } maw && Arena.Dist(maw.X, maw.Y, s.X, s.Y) < 13)
        {
            var away = Heading(s.X - maw.X, s.Y - maw.Y);
            input.Turn = TurnTo(s, away);
            input.Thrust = Math.Abs(Diff(s, away)) <= 3;
            if (Arena.Dist(maw.X, maw.Y, s.X, s.Y) < 9) Let(ref input);
            return input;
        }
        if (swing > 20 && r.Len > 8) input.Reel = true;

        // Co-op: sling the partner through a pack.
        if (o is Ship partner)
        {
            if (swing > partnerSling || target == null) Let(ref input);
            else if (Aligned(o, target.Value, 0.9f) && o.Speed > Arena.FlingSpeed * 1.2f) Let(ref input);
            return input;
        }

        if (f.Mode == ArenaMode.Tug && o is Thing { Kind: Kind.Core })
        {
            // Drag it toward the rival's goal line, reeling in as it gets close.
            var goalY = s.Id == 0 ? Arena.GoalTop : Arena.GoalBottom;
            var wallY = s.Id == 0 ? Arena.Min : Arena.Max;
            input = default;
            input.Hook = blue = true;
            var toward = Heading((32 - s.X) * 0.4f, wallY - s.Y);
            input.Turn = TurnTo(s, toward);
            input.Thrust = Math.Abs(Diff(s, toward)) <= 2;
            input.Reel = MathF.Abs(o.Y - goalY) < 14;
            // Losing a tug of war: let go, and go after the rival instead.
            var losing = s.Id == 0 ? o.Vy > 0.05f : o.Vy < -0.05f;
            var contested = f.Ropes.Any(x => !x.Gone && x.B == o && x.Owner != s.Id);
            tugLosing = contested && losing ? tugLosing + 1 : 0;
            if (tugLosing > 50 || swing > 900) Let(ref input);
            return input;
        }

        if (s.OverloadReady && o is Thing held && held.Kind != Kind.Junk && target != null &&
            f.Things.Count(t => t.Active && t.IsFoe && Arena.Dist(t.X, t.Y, o.X, o.Y) < 11) >= 2)
            input.Overload = true;

        // Lash: tie what you hold to another foe, sometimes (always worth trying in the LASH trial).
        if (wantLash && swing > 30 && lashCool == 0 && o is Thing)
        {
            var other = f.Things.Where(t => t.Hookable && t != o && t.Kind != Kind.Post && Arena.Dist(t.X, t.Y, s.X, s.Y) < 20)
                .OrderBy(t => Arena.Dist(t.X, t.Y, s.X, s.Y)).FirstOrDefault();
            if (other != null)
            {
                var want = Heading(other.X - s.X, other.Y - s.Y);
                input.Turn = TurnTo(s, want);
                if (Math.Abs(Diff(s, want)) <= 1)
                {
                    input.FirePressed = true;
                    lashCool = 90;
                    wantLash = false;
                }
                return input;
            }
        }

        if (target != null && swing > 26 && o.Speed > Arena.FlingSpeed * 1.15f && Aligned(o, target.Value, 0.93f)) Let(ref input);
        if (swing > 260) Let(ref input);
        if (f.Orbs.Any(b => Arena.Dist(b.X, b.Y, s.X, s.Y) < 7)) Let(ref input);
        return input;
    }

    private static bool Threatened(Arena f, Ship s, Body held)
    {
        foreach (var t in f.Things)
        {
            if (!t.Active || t == held || !t.IsFoe && !(t.Kind == Kind.Mine && t.Arm > 0)) continue;
            if (f.Ropes.Any(r => !r.Gone && r.Owner == s.Id && (r.A == t || r.B == t))) continue;
            var reach = t.Kind == Kind.Mine ? 11 : t.Kind == Kind.Lancer && t.Dash > 0 ? 10 : 4.5f;
            if (Arena.Dist(t.X, t.Y, s.X, s.Y) < t.R + reach) return true;
        }
        return false;
    }

    private void Let(ref ShipInput input)
    {
        input.Hook = blue = false;
        swing = 0;
    }

    /// <summary>Thrusts round the rope's far end so whatever's on it swings.</summary>
    private void Orbit(Ship s, Rope r, ref ShipInput input)
    {
        var o = r.B;
        var dx = o.X - s.X;
        var dy = o.Y - s.Y;
        var d = MathF.Max(0.01f, MathF.Sqrt(dx * dx + dy * dy));
        // Turn the swing away from a wall it would drag the ship into.
        if (swing == 1) swingDir = random.Next(2) * 2 - 1;
        var tang = Heading(-dy / d * swingDir, dx / d * swingDir);
        var tx = s.X + MathF.Cos(tang * MathF.PI / 8) * 8;
        var ty = s.Y + MathF.Sin(tang * MathF.PI / 8) * 8;
        if (tx < 4 || tx > 60 || ty < 4 || ty > 60) swingDir = -swingDir;
        input.Turn = TurnTo(s, tang);
        input.Thrust = Math.Abs(Diff(s, tang)) <= 3;
    }

    private static bool Aligned(Body o, (float X, float Y) t, float cos)
    {
        var tx = t.X - o.X;
        var ty = t.Y - o.Y;
        var td = MathF.Sqrt(tx * tx + ty * ty);
        var sp = o.Speed;
        if (td < 0.01f || sp < 0.01f) return false;
        return (o.Vx * tx + o.Vy * ty) / (sp * td) > cos;
    }

    private static (float X, float Y)? FlingTarget(Arena f, Ship s, Body held)
    {
        if (f.Mode == ArenaMode.Duel)
        {
            var rival = f.Ships[1 - s.Id];
            if (!rival.Alive) return null;
            // A rival on the rope goes into the nearest wall; anything else goes at the rival.
            if (held == rival)
            {
                var wx = rival.X < 32 ? Arena.Min : Arena.Max;
                var wy = rival.Y < 32 ? Arena.Min : Arena.Max;
                return MathF.Abs(rival.X - wx) < MathF.Abs(rival.Y - wy) ? (wx, rival.Y) : (rival.X, wy);
            }
            return (rival.X, rival.Y);
        }
        var targets = f.Targets(held, s.Id).ToList();
        if (targets.Count == 0) return null;
        // The middle of the nearest group of targets.
        var near = targets.OrderBy(t => Arena.Dist(t.X, t.Y, held.X, held.Y)).First();
        var group = targets.Where(t => Arena.Dist(t.X, t.Y, near.X, near.Y) < 10).ToList();
        return (group.Average(t => t.X), group.Average(t => t.Y));
    }

    // ---------- Free ----------

    private ShipInput Roam(Arena f, Ship s, ShipInput input)
    {
        input.Hook = blue;
        var speed = s.Speed;

        // Danger first.
        var flee = Danger(f, s);
        if (flee is { } away)
        {
            var want = Heading(away.X, away.Y);
            input.Turn = TurnTo(s, want);
            input.Thrust = Math.Abs(Diff(s, want)) <= 3 && speed < 0.65f;
            // Shoot what's coming if it's in front.
            if (f.GunOn && Math.Abs(Diff(s, (want + 8) % 16)) <= 1) input.Fire = true;
            return input;
        }
        var margin = f.WallsWarn || f.WallsLive ? 11 : 8;
        if ((s.X < margin || s.X > 64 - margin || s.Y < margin || s.Y > 64 - margin) && (speed > 0.2f || f.WallsWarn || f.WallsLive))
        {
            var want = Heading(32 - s.X, 32 - s.Y);
            input.Turn = TurnTo(s, want);
            input.Thrust = Math.Abs(Diff(s, want)) <= 2;
            return input;
        }

        // Rescue a partner's pod.
        var pod = f.Ships.FirstOrDefault(o => o != s && o.Pod > 0);
        if (pod != null)
        {
            var d = Arena.Dist(pod.X, pod.Y, s.X, s.Y);
            var want = Heading(pod.X - s.X, pod.Y - s.Y);
            input.Turn = TurnTo(s, want);
            if (d < s.HookRange - 2 && Math.Abs(Diff(s, want)) <= 1) Press(ref input);
            else if (Math.Abs(Diff(s, want)) <= 1 && speed < 0.5f) input.Thrust = true;
            return input;
        }

        if (f.Mode == ArenaMode.Tug) return Tug(f, s, input);

        // Something worth grabbing nearby?
        var grab = GrabCandidate(f, s);
        if (grab != null)
        {
            var want = Heading(grab.X - s.X, grab.Y - s.Y);
            input.Turn = TurnTo(s, want);
            var d = Arena.Dist(grab.X, grab.Y, s.X, s.Y);
            if (Math.Abs(Diff(s, want)) <= 1 && d < s.HookRange - 2)
            {
                Press(ref input);
                wantLash = !f.GunOn && f.Trial?.Name == "LASH" || random.NextDouble() < 0.2;
                if (grab is Ship) partnerSling = 50 + random.Next(40);
            }
            else if (Math.Abs(Diff(s, want)) <= 1 && d > 16 && speed < 0.45f) input.Thrust = true;
            return input;
        }

        // Shoot the nearest foe, leading it.
        var (tx, ty, tvx, tvy, dist, have) = ShootTarget(f, s);
        var scrap = f.Scraps.Where(o => Arena.Dist(o.X, o.Y, s.X, s.Y) < 14).OrderBy(o => Arena.Dist(o.X, o.Y, s.X, s.Y)).FirstOrDefault();
        if (have)
        {
            var lead = dist / Arena.ShotSpeed;
            var want = Heading(tx - s.X + (tvx - s.Vx) * lead, ty - s.Y + (tvy - s.Vy) * lead);
            want = (want + wobble + 16) % 16;
            var chasing = scrap != null && dist > 16 && s.Scrap < Arena.ScrapFull;
            if (chasing) want = Heading(scrap!.X - s.X, scrap.Y - s.Y);
            if (!f.GunOn) want = Heading(tx - s.X, ty - s.Y);
            input.Turn = TurnTo(s, want);
            var aligned = Math.Abs(Diff(s, want)) <= 1;
            if (aligned && (dist > (f.GunOn ? 24 : 12) || chasing) && speed < 0.45f) input.Thrust = true;
            if (f.GunOn && aligned && !chasing && dist < 36) input.Fire = true;
            if (s.OverloadReady && f.Things.Count(t => t.Active && t.IsFoe && Arena.Dist(t.X, t.Y, s.X, s.Y) < 10) >= 3) input.Overload = true;
            return input;
        }
        if (scrap != null)
        {
            var want = Heading(scrap.X - s.X, scrap.Y - s.Y);
            input.Turn = TurnTo(s, want);
            input.Thrust = Math.Abs(Diff(s, want)) <= 1 && speed < 0.4f;
            return input;
        }
        // Nothing to do: drift back to the middle.
        var home = Heading(32 - s.X, 40 - s.Y);
        input.Turn = TurnTo(s, home);
        input.Thrust = Arena.Dist(s.X, s.Y, 32, 40) > 12 && Math.Abs(Diff(s, home)) <= 1 && speed < 0.3f;
        return input;
    }

    private void Press(ref ShipInput input)
    {
        // A fresh press needs Blue up for a tick first.
        if (blue)
        {
            input.Hook = blue = false;
            return;
        }
        input.Hook = blue = true;
    }

    /// <summary>The way out of the nearest threat, or null.</summary>
    private static (float X, float Y)? Danger(Arena f, Ship s)
    {
        float ax = 0, ay = 0;
        var any = false;
        void Away(float x, float y, float w)
        {
            var dx = s.X - x;
            var dy = s.Y - y;
            var d = MathF.Max(0.5f, MathF.Sqrt(dx * dx + dy * dy));
            ax += dx / d * w;
            ay += dy / d * w;
            any = true;
        }
        foreach (var t in f.Things)
        {
            if (!t.Active || t.Kind is Kind.Post or Kind.Junk or Kind.Core) continue;
            if (f.Ropes.Any(r => !r.Gone && r.Owner >= 0 && f.Friendly(r.Owner, s.Id) && (r.A == t || r.B == t))) continue;
            if (t.Flung > 0 && t.FlungBy >= 0 && f.Friendly(t.FlungBy, s.Id)) continue;
            var d = Arena.Dist(t.X, t.Y, s.X, s.Y);
            var reach = t.Kind switch
            {
                Kind.Mine => t.Hot ? 0 : t.Arm > 0 ? 12 : 6,
                Kind.Lancer => t.Dash > 0 || t.T % 200 > 140 ? 12 : 6,
                Kind.Hunter => 9,
                Kind.Bulwark => 8,
                _ => 5.5f,
            };
            if (t.Flung > 0) reach = 10;
            if (d < t.R + reach) Away(t.X, t.Y, 1);
        }
        foreach (var o in f.Orbs)
            if (Arena.Dist(o.X, o.Y, s.X, s.Y) < 9)
                Away(o.X, o.Y, 1);
        foreach (var b in f.Blasts)
            if (b.Owner < 0 || !f.Friendly(b.Owner, s.Id))
                if (Arena.Dist(b.X, b.Y, s.X, s.Y) < b.Max + 3)
                    Away(b.X, b.Y, 1);
        if (f.Twins is { Linked: true } tw && Arena.SegDist(s.X, s.Y, tw.A.X, tw.A.Y, tw.B.X, tw.B.Y) < 6)
        {
            var mx = (tw.A.X + tw.B.X) / 2;
            var my = (tw.A.Y + tw.B.Y) / 2;
            Away(mx, my, 1);
        }
        if (f.Maw is { } m && Arena.Dist(m.X, m.Y, s.X, s.Y) < 14) Away(m.X, m.Y, 2);
        if (f.Anchor is { } a && Arena.Dist(a.X, a.Y + 2, s.X, s.Y) < 15) Away(a.X, a.Y, 1);
        if (f.Mode == ArenaMode.Duel)
        {
            var rival = f.Ships[1 - s.Id];
            if (rival.Alive && f.TetherOf(rival) is { Hot: true } rr && Arena.Dist(rr.B.X, rr.B.Y, s.X, s.Y) < 14) Away(rr.B.X, rr.B.Y, 1);
        }
        return any ? (ax, ay) : null;
    }

    private Body? GrabCandidate(Arena f, Ship s)
    {
        var foes = f.Things.Count(t => t.Active && t.IsFoe) + (f.BossFight ? 3 : 0);
        Body? best = null;
        var bd = float.MaxValue;
        foreach (var t in f.Things)
        {
            if (!t.Hookable || t.Flung > 0 || f.Held(t)) continue;
            var worth = t.Kind switch
            {
                Kind.Mine => !t.Hot && t.Arm == 0 && foes > 0,
                Kind.Bulwark => f.GunOn || !f.Things.Any(o => o.Active && o.Kind is Kind.Junk or Kind.Mine),
                Kind.Junk => f.Mode == ArenaMode.Duel || foes > 1,
                // A drone in a crowd is a club for the rest of it.
                Kind.Drone or Kind.Lancer => !f.GunOn || f.Things.Count(o => o != t && o.Active && o.IsFoe && Arena.Dist(o.X, o.Y, t.X, t.Y) < 14) >= 2,
                Kind.Reeler => true,
                _ => false,
            };
            if (!worth) continue;
            var d = Arena.Dist(t.X, t.Y, s.X, s.Y);
            if (d > 20 || d < 4) continue;
            if (d < bd) (bd, best) = (d, t);
        }
        if (f.Mode == ArenaMode.Duel)
        {
            var rival = f.Ships[1 - s.Id];
            var d = Arena.Dist(rival.X, rival.Y, s.X, s.Y);
            if (rival.Alive && rival.Inv <= 0 && d < 18 && d < bd + 4) best = rival;
        }
        if (f.Mode == ArenaMode.Coop && best == null)
        {
            var partner = f.Ships[1 - s.Id];
            var pack = f.Things.Count(t => t.Active && t.Cuttable && Arena.Dist(t.X, t.Y, s.X, s.Y) < 22);
            if (partner.Alive && pack >= 4 && Arena.Dist(partner.X, partner.Y, s.X, s.Y) is > 6 and < 16 && random.NextDouble() < 0.02) best = partner;
        }
        return best;
    }

    private static (float, float, float, float, float, bool) ShootTarget(Arena f, Ship s)
    {
        float tx = 0, ty = 0, tvx = 0, tvy = 0, best = float.MaxValue;
        var have = false;
        if (f.Versus)
        {
            var rival = f.Ships[1 - s.Id];
            if (rival.Alive && rival.Inv <= 0) (tx, ty, tvx, tvy, best, have) = (rival.X, rival.Y, rival.Vx, rival.Vy, Arena.Dist(rival.X, rival.Y, s.X, s.Y), true);
            return (tx, ty, tvx, tvy, best, have);
        }
        foreach (var t in f.Things)
        {
            if (!t.Active || !t.IsFoe) continue;
            if (t.Kind == Kind.Hunter && f.Twins is { Linked: true }) continue;
            if (t.Kind == Kind.Bulwark && f.GunOn && MathF.Abs(Arena.AngleDiff(MathF.Atan2(s.Y - t.Y, s.X - t.X), t.Angle)) < 1.3f) continue;
            var d = Arena.Dist(t.X, t.Y, s.X, s.Y);
            if (d < best) (tx, ty, tvx, tvy, best, have) = (t.X, t.Y, t.Vx, t.Vy, d, true);
        }
        if (f.Anchor is { Open: true } a)
        {
            var d = Arena.Dist(a.X, a.Y, s.X, s.Y);
            if (d < best) (tx, ty, tvx, tvy, best, have) = (a.X, a.Y, 0, 0, d, true);
        }
        return (tx, ty, tvx, tvy, best, have);
    }

    // ---------- Tug and Hot Mine ----------

    private ShipInput Tug(Arena f, Ship s, ShipInput input)
    {
        var core = f.Core;
        if (core == null) return input;
        var rival = f.Ships[1 - s.Id];
        // The rival has it: shoot them off it.
        if (rival.Alive && f.TetherOf(rival)?.B == core && Arena.Dist(rival.X, rival.Y, s.X, s.Y) < 30)
        {
            var at = Heading(rival.X - s.X, rival.Y - s.Y);
            input.Turn = TurnTo(s, at);
            input.Fire = Math.Abs(Diff(s, at)) <= 1;
            input.Thrust = Math.Abs(Diff(s, at)) <= 1 && Arena.Dist(rival.X, rival.Y, s.X, s.Y) > 16 && s.Speed < 0.5f;
            return input;
        }
        var d = Arena.Dist(core.X, core.Y, s.X, s.Y);
        var want = Heading(core.X - s.X, core.Y - s.Y);
        input.Turn = TurnTo(s, want);
        var aligned = Math.Abs(Diff(s, want)) <= 1;
        if (aligned && d < s.HookRange - 2) Press(ref input);
        else if (aligned && d > 12 && s.Speed < 0.5f) input.Thrust = true;
        if (rival.Alive && Math.Abs(Diff(s, Heading(rival.X - s.X, rival.Y - s.Y))) <= 1) input.Fire = true;
        return input;
    }

    private ShipInput HotMine(Arena f, Ship s, Rope? tether, ShipInput input)
    {
        var rival = f.Ships[1 - s.Id];
        var m = f.HotMine;
        if (tether != null && m != null && tether.B == m)
        {
            // It: swing the mine and throw it at the rival.
            swing++;
            Orbit(s, tether, ref input);
            if (swing > 20 && tether.Len > 7) input.Reel = true;
            var lead = (rival.X + rival.Vx * 20, rival.Y + rival.Vy * 20);
            var close = Arena.Dist(m.X, m.Y, rival.X, rival.Y) < 30;
            if (swing > 30 && m.Speed > Arena.FlingSpeed * 1.2f && close && Aligned(m, lead, 0.95f))
            {
                // A fresh press throws: Blue up for one tick, then down.
                if (!blue) input.Hook = blue = true;
                else input.Hook = blue = false;
                if (input.Hook) swing = 0;
            }
            else input.Hook = blue = false;
            return input;
        }
        swing = 0;
        input.Hook = blue = false;
        // Not it: keep the mine and the walls away, and knock the rival about with bolts.
        if (m != null && Arena.Dist(m.X, m.Y, s.X, s.Y) < 16)
        {
            var away = Heading(s.X - m.X + (32 - s.X) * 0.4f, s.Y - m.Y + (32 - s.Y) * 0.4f);
            input.Turn = TurnTo(s, away);
            input.Thrust = Math.Abs(Diff(s, away)) <= 2 && s.Speed < 0.7f;
            return input;
        }
        var want = Heading(rival.X - s.X, rival.Y - s.Y);
        input.Turn = TurnTo(s, want);
        if (Math.Abs(Diff(s, want)) <= 1) input.Fire = true;
        return input;
    }

    // ---------- Headings ----------

    private static int Diff(Ship s, int want) => ((want - s.Heading + 24) % 16) - 8;

    private static int TurnTo(Ship s, int want) => Math.Sign(Diff(s, want));

    private static int Heading(float dx, float dy)
    {
        var h = (int)MathF.Round(MathF.Atan2(dy, dx) / (MathF.PI / 8));
        return (h % 16 + 16) % 16;
    }
}
