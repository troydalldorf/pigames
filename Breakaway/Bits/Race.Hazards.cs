using static Breakaway.Bits.K;

namespace Breakaway.Bits;

public sealed partial class Race
{
    // ---------------------------------------------------------------- computer drivers

    public CarInput BotInput(Car c)
    {
        double target = c.Lane, lo = -0.8, hi = 0.8;
        for (var k = 0; k < 36; k++)
        {
            var s = T.SegAt(c.D + 2 + k * SEG);
            if (s.Ramp) { lo = -0.3; hi = 0.3; break; }
            if (s.Split != 0)
            {
                var key = (int)(s.I + LapOf(c));
                if (c.FkI == null || Math.Abs(c.FkI.Value - key) > 40)
                {
                    c.FkI = key;
                    c.Route = Hash(c.Id * 7.7 + key * 0.013) < 0.25 ? -1 : 1;
                }
                var r = c.Side != 0 ? c.Side : c.Route;
                if (r < 0) { lo = -0.8; hi = -0.25; }
                else { lo = 0.25; hi = 0.85; }
                break;
            }
            if (s.Crane != null)
            {
                if (k > 18) break;
                // pick a side once, from where the girder will be on arrival, then keep clear of it
                double t = k * SEG / Math.Max(10, c.Speed), gx = Math.Sin((Tm + t) * 1.15 + s.Crane.Ph) * ROADW * 0.58;
                var ci = (int)(s.I + LapOf(c));
                if (c.CrI != ci)
                {
                    c.CrI = ci;
                    c.CrSide = gx > 0 ? -1 : 1;
                }
                if (c.CrSide < 0) hi = Math.Max(-0.95, Math.Min(hi, (gx - CR_HALF - 2.1) / ROADW));
                else lo = Math.Min(0.95, Math.Max(lo, (gx + CR_HALF + 2.1) / ROADW));
                break;
            }
            if (s.Grp >= 0 && T.Groups[s.Grp].Side != 'A')
            {
                var g = T.Groups[s.Grp];
                if (g.Side == 'L') lo = 0.4;
                else if (g.Side == 'R') hi = -0.4;
                else { lo = -0.3; hi = 0.3; }
                break;
            }
        }
        foreach (var o in Cars)
        {
            if (o == c || o.Falling > 0) continue;
            var dz = o.D - c.D;
            if (dz > 0 && dz < 14 && Math.Abs(o.X - target) < 0.35) target = o.X + (o.X > 0 ? -0.55 : 0.55);
        }
        target = Clamp(target, lo, hi);
        var cur = T.SegAt(c.D);
        var sp = c.Speed / VMAX;
        var steer = Clamp((target - c.X) * 3 + cur.Curve * sp * sp * 0.24 / 1.5, -1, 1);
        return new CarInput { Steer = steer, Boost = c.Nitro > 0.95 && Hash(Frame + c.Id) < 0.02, Power = BotPower(c) };
    }

    private bool BotPower(Car c)
    {
        if (c.Pc < 1 || Phase != RacePhase.Race || Rnd() > 0.05) return false;
        var k = c.Pw.Key;
        var near = 0;
        bool behindFast = false, ahead = false;
        foreach (var o in Cars)
        {
            if (o == c || o.Falling > 0 || o.Crash > 0) continue;
            var dd = o.D - c.D;
            if (Math.Abs(dd) < 18) near++;
            if (dd < 0 && dd > -14 && o.Speed > c.Speed + 4) behindFast = true;
            if (dd > 25 && dd < 140) ahead = true;
        }
        switch (k)
        {
            case "rocket": return ahead && Rnd() < 0.3;
            case "shield": return behindFast;
            case "shock": return near >= 2;
            case "hover":
                for (var j = 2; j < 12; j++)
                {
                    var s = T.SegAt(c.D + j * SEG);
                    if (s.Grp >= 0 && T.Groups[s.Grp].State == GState.Fall) return true;
                }
                return false;
        }
        return false;
    }

    // ---------------------------------------------------------------- collapsing and building road

    // Slabs rise out of the abyss one after another, each landing with a flash, well before the leader arrives.
    private void BuildStep(Group g, double gs, double ge, double maxD, double minD, double v)
    {
        if (g.State == GState.Armed)
        {
            if (Phase != RacePhase.Count && maxD >= gs - (30 + v * 1.5))
            {
                g.State = GState.Build;
                g.T = 0;
                foreach (var c in Cars)
                    if (c.Player >= 0 && gs - c.D < 200) Say(c, "BUILDING");
                EmitAt(Ev.Build, gs);
            }
            return;
        }
        g.T += DT;
        if (g.State == GState.Build)
        {
            var done = true;
            for (var j = 0; j < g.N; j++)
            {
                var s = T.Segs[g.Start + j];
                var p = Clamp((g.T - j * 0.04) / 0.7, 0, 1);
                var was = s.FallL;
                s.FallL = s.FallR = 90 * Math.Pow(1 - p, 2.2);
                if (Island && !s.SplashL && s.Y1 - s.FallL > T.SeaY)
                {
                    // out of the sea it comes
                    s.SplashL = s.SplashR = true;
                    Splash(gs + j * SEG + SEG / 2.0, 0, 1.4, j % 4 == 0);
                }
                if (p < 1) done = false;
                if (p > 0 && p < 1 && (Frame & 3) == j % 4)
                {
                    foreach (var sx in new[] { -0.8, 0.8 })
                        Debris.Add(new Debris { D = gs + j * SEG + SEG / 2.0, X = sx * ROADW, Y = s.Y1 - s.FallL - 1, Vy = -6, Life = 0.5, Max = 0.5, Size = 0.5, C = new double[] { 120, 220, 255 }, E = 1.8, Shrink = true });
                }
                else if (was > 0)
                {
                    var d = gs + j * SEG + SEG / 2.0;
                    Burst(d, -ROADW * 0.95, s.Y1, new double[] { 255, 200, 110 }, 3, 3, 0.35, 1.8);
                    Burst(d, ROADW * 0.95, s.Y1, new double[] { 255, 200, 110 }, 3, 3, 0.35, 1.8);
                    Lights.Add(new Light { D = d, X = 0, Y = s.Y1 + 0.5, P = 1.2, Life = 0.25, Max = 0.25 });
                    if (p >= 1 && j % 3 == 0) EmitAt(Ev.BuildSlab, d);
                }
            }
            if (done) g.State = GState.Built;
        }
        if (minD >= ge + 10)
        {
            g.State = GState.Armed;
            g.K++;
            g.T = 0;
            for (var j = 0; j < g.N; j++)
            {
                var s = T.Segs[g.Start + j];
                s.FallL = s.FallR = 90;
                s.VL = s.VR = 0;
                s.SplashL = s.SplashR = false;
            }
        }
    }

    private void UpdateGroups()
    {
        double maxD = -1e9, minD = 1e9;
        var lead = Cars[0];
        foreach (var c in Cars)
        {
            if (c.D > maxD)
            {
                maxD = c.D;
                lead = c;
            }
            minD = Math.Min(minD, c.D);
        }
        var v = Math.Max(30, lead.Speed);
        foreach (var g in T.Groups)
        {
            double gs = g.K * T.Len + g.Start * SEG, ge = gs + g.N * SEG;
            if (g.Side == 'A')
            {
                BuildStep(g, gs, ge, maxD, minD, v);
                continue;
            }
            if (g.State == GState.Armed)
            {
                // warn for 1.4 s, drop when the leader is ~20 m away; a tower starts earlier so its fall is seen
                var reach = g.Tower != null ? 20 + v * 2.4 : 20 + v * 1.4;
                if (Phase != RacePhase.Count && maxD >= gs - reach)
                {
                    g.State = GState.Warn;
                    g.T = 0;
                    if (g.Tower != null)
                        foreach (var c in Cars)
                            if (c.Player >= 0 && gs - c.D < 260) Say(c, "TOWER!");
                }
                continue;
            }
            g.T += DT;
            if (g.Tower != null) TowerStep(g, gs);
            if (g.State == GState.Warn && g.T > 1.4)
            {
                g.State = GState.Fall;
                g.T = 0;
                foreach (var w in Views) w.Rumble = 0.6;
                EmitAt(Ev.Collapse, gs);
            }
            if (g.State == GState.Fall)
            {
                for (var j = 0; j < g.N; j++)
                {
                    var s = T.Segs[g.Start + j];
                    if (g.Tower != null ? g.Tower.HitT < 0 || g.T - g.Tower.HitT < j * 0.02 : g.T < j * 0.05) continue;
                    for (var si = 0; si < 2; si++)
                    {
                        var side = si == 0 ? 'L' : 'R';
                        if (g.Side != 'B' && g.Side != side) continue;
                        var fall = side == 'L' ? s.FallL : s.FallR;
                        if (fall > 300) continue;
                        if (fall == 0) SpawnDebris(gs + j * SEG + SEG / 2.0, side, s);
                        if (side == 'L')
                        {
                            s.VL += G * 0.75 * DT;
                            s.FallL += s.VL * DT;
                        }
                        else
                        {
                            s.VR += G * 0.75 * DT;
                            s.FallR += s.VR * DT;
                        }
                        if (Island)
                        {
                            var nf = side == 'L' ? s.FallL : s.FallR;
                            ref var done = ref side == 'L' ? ref s.SplashL : ref s.SplashR;
                            if (!done && s.Y0 - nf < T.SeaY)
                            {
                                done = true;
                                Splash(gs + j * SEG + SEG / 2.0, (side == 'L' ? -0.5 : 0.5) * ROADW, 1.6, j % 3 == 0);
                            }
                        }
                    }
                }
            }
            if (minD >= ge + 10)
            {
                g.State = GState.Armed;
                g.K++;
                g.T = 0;
                if (g.Tower != null)
                {
                    g.Tower.Th = 0;
                    g.Tower.Drop = 0;
                    g.Tower.Vd = 0;
                    g.Tower.HitT = -1;
                }
                for (var j = 0; j < g.N; j++)
                {
                    var s = T.Segs[g.Start + j];
                    s.FallL = s.FallR = s.VL = s.VR = 0;
                    s.SplashL = s.SplashR = false;
                }
            }
        }
    }

    // The tower creaks over during the warning, then falls across the deck. On impact the deck under it
    // gives way and tower and slabs drop into the abyss together; the ramp before it clears the hole.
    private void TowerStep(Group g, double gs)
    {
        var tw = g.Tower!;
        double d = gs + (tw.Seg - g.Start) * SEG + 6, x = tw.Side * tw.X0, bse = T.Segs[tw.Seg].Y0 - 2;
        if (g.State == GState.Warn)
        {
            tw.Th = 0.1 * Math.Pow(g.T / 1.4, 2) + Math.Sin(g.T * 40) * 0.004;
            if ((Frame & 3) == 0) Burst(d, x, bse + 2, new double[] { 255, 200, 120 }, 2, 4, 0.4, 1.6);
            return;
        }
        if (g.State != GState.Fall) return;
        tw.Th = Math.Min(1.85, 0.1 + 1.4 * g.T * g.T);
        if (tw.HitT < 0 && tw.Th >= 1.35)
        {
            tw.HitT = g.T;
            tw.Vd = 9;
            Burst(d, x - tw.Side * 8, bse + 3, new double[] { 110, 105, 125 }, 30, 9, 1.6, 0);
            Burst(d, x - tw.Side * 8, bse + 4, new double[] { 255, 190, 110 }, 12, 7, 1.0, 1.5);
            Burst(d, x - tw.Side * 8, bse + 2, new double[] { 70, 66, 84 }, 14, 4, 1.8, 0);
            Lights.Add(new Light { D = d, X = x - tw.Side * 8, Y = bse + 3, P = 5, Life = 0.8, Max = 0.8 });
            EmitAt(Ev.TowerHit, d);
            for (var i = 0; i < Views.Length; i++)
            {
                if (Math.Abs(gs - Cars[i].D) >= 220) continue;
                Views[i].Shake = Math.Max(Views[i].Shake, 0.6);
                if (Cars[i].D < gs) Say(Cars[i], "JUMP!");
            }
        }
        if (tw.HitT >= 0)
        {
            tw.Vd += G * DT;
            tw.Drop += tw.Vd * DT;
        }
    }

    private static readonly double[][] DEB = { new double[] { 255, 120, 40 }, new double[] { 255, 60, 150 }, new double[] { 120, 100, 150 }, new double[] { 255, 190, 80 }, new double[] { 90, 80, 120 } };

    private void SpawnDebris(double d, char side, Seg s)
    {
        if (Debris.Count > 220) return;
        var sx = side == 'L' ? -1 : 1;
        for (var i = 0; i < 6; i++)
        {
            double r = Hash(d * 3.1 + i * 7.7 + Frame), q = Hash(r * 91);
            Debris.Add(new Debris
            {
                D = d + (r - 0.5) * 3, X = sx * ROADW * (0.1 + r * 0.85), Y = s.Y0, Vx = sx * (1 + r * 4), Vy = 3 + q * 6,
                Life = 2.2, Max = 2.2, Size = 0.7 + q * 1.1, C = DEB[i % 5],
            });
        }
    }

    // ---------------------------------------------------------------- the sea (Island Run)

    /// <summary>A white splash where something meets the sea: droplets thrown up and a brief light.</summary>
    private void Splash(double d, double x, double size, bool sound = true)
    {
        var y = T.SeaY;
        var n = (int)Math.Round(6 * size);
        for (var i = 0; i < n && Debris.Count < 320; i++)
        {
            var a = Rnd() * Math.PI * 2;
            var c = Rnd() < 0.3 ? Foam2 : Foam;
            Debris.Add(new Debris
            {
                D = d + Math.Sin(a) * size, X = x + Math.Cos(a) * size, Y = y + 0.2, Vx = Math.Cos(a) * (1.5 + Rnd() * 2.5) * size,
                Vy = (5 + Rnd() * 7) * Math.Sqrt(size), Vd = Math.Sin(a) * 2 * size, Life = 0.9, Max = 0.9, Size = 0.5 + Rnd() * 0.5 * size,
                C = c, E = 1.3, Shrink = true, Splash = true,
            });
        }
        Lights.Add(new Light { D = d, X = x, Y = y + 1, P = 1.5 * size, Life = 0.25, Max = 0.25, C = new[] { 0.8, 0.9, 1.0 } });
        if (sound) EmitAt(Ev.Splash, d, (int)Math.Round(size * 10));
    }

    private static readonly double[] Foam = { 235, 245, 255 }, Foam2 = { 140, 230, 235 };

    private void SeaDebris()
    {
        var sea = T.SeaY;
        var n = Debris.Count;
        for (var i = 0; i < n; i++)
        {
            var b = Debris[i];
            if (b.Life <= 0 || b.Y >= sea) continue;
            if (b.Splash)
            {
                if (b.Y < sea - 0.3) b.Life = 0;
                continue;
            }
            b.Life = 0;
            if (Debris.Count < 300) Splash(b.D, b.X, b.Size > 0.9 ? 0.6 : 0.35, false);
        }
    }

    // ---------------------------------------------------------------- crane and maglev

    public double CraneX(Crane c) => Math.Sin(Tm * 1.15 + c.Ph) * ROADW * 0.58;

    private void UpdateHazards()
    {
        foreach (var cr in T.Cranes)
        {
            double cd = cr.Seg * SEG + SEG / 2.0, gx = CraneX(cr);
            foreach (var c in Cars)
            {
                if (c.Crash > 0 || c.Falling > 0 || c.Inv > 0 || Phase != RacePhase.Race) continue;
                var z = Wrap(c.D, T.Len);
                var ahead = cd - z;
                if (c.Player >= 0 && ahead > 60 && ahead < 62.5 && c.Speed > 10)
                {
                    if (c.Msg != "CRANE!" || c.MsgT <= 0) Emit(Ev.Crane, c);
                    Say(c, "CRANE!");
                }
                if (Math.Abs(ahead - 2) > 1.4 || c.Y - T.BaseY(c.D) > CR_Y1 + 0.2) continue;
                if (Math.Abs(CX(c) - gx) > CR_HALF + 0.85) continue;
                if (c.Shielded)
                {
                    Burst(c.D + 2, gx, c.Y + 1, new double[] { 255, 200, 60 }, 10, 5, 0.5, 1.6);
                    continue;
                }
                Wreck(c, null);
                Burst(c.D + 2, gx, c.Y + 1, new double[] { 255, 160, 40 }, 12, 6, 0.7, 1.4);
            }
        }
        // the maglev crosses overhead just ahead of the leading player, once a lap
        var lead = Cars[0];
        foreach (var c in Cars)
            if (c.Player >= 0 && c.D > lead.D) lead = c;
        foreach (var m in T.Maglevs)
        {
            double md = m.Seg * SEG, z = Wrap(lead.D, T.Len);
            var lap = (int)Math.Floor((lead.D + 150) / T.Len);
            var ahead = md - z;
            if (ahead < -T.Len / 2) ahead += T.Len;
            // launch so the train is over the road just as the player arrives
            if (m.K != lap && ahead > 0 && ahead / Math.Max(15, lead.Speed) < 1.6 && Phase == RacePhase.Race)
            {
                m.K = lap;
                m.X = 23 - 80 * 1.25;
                m.Lap = lap;
                EmitAt(Ev.Maglev, lead.D);
            }
            if (m.X < 200)
            {
                m.X += 80 * DT;
                if (Math.Abs(m.X - 20) < 40)
                    foreach (var w in Views) w.Rumble = Math.Max(w.Rumble, 0.1);
            }
        }
    }

    // ---------------------------------------------------------------- power-ups and wrecks

    private void Burst(double d, double x, double y, double[] col, int n, double up, double life, double glow)
    {
        for (var i = 0; i < n && Debris.Count < 320; i++)
        {
            double r = Rnd(), q = Rnd();
            Debris.Add(new Debris
            {
                D = d + (r - 0.5) * 2, X = x + (q - 0.5) * 2, Y = y, Vx = (Rnd() - 0.5) * 8, Vy = up * (0.4 + Rnd()),
                Vd = (Rnd() - 0.3) * 10, Life = life, Max = life, Size = 0.25 + Rnd() * 0.35, C = col, E = glow, Shrink = true,
            });
        }
    }

    private void UsePower(Car c)
    {
        c.Pc = 0;
        var k = c.Pw.Key;
        var x = CX(c);
        if (c.Player >= 0) Say(c, c.Pw.Name);
        Emit(Ev.Power, c, 0, k);
        if (k == "shield") c.Pa = 3;
        else if (k == "hover") c.Pa = 2.5;
        else if (k == "shock")
        {
            for (var i = 0; i < 28; i++)
            {
                var a = i / 28.0 * Math.PI * 2;
                Debris.Add(new Debris
                {
                    D = c.D + 2, X = x, Y = c.Y + 0.5, Vx = Math.Cos(a) * 26, Vd = Math.Sin(a) * 26 + c.Speed, Vy = 1, Life = 0.45, Max = 0.45,
                    Size = 0.6, C = new double[] { 170, 110, 255 }, E = 2.2, Shrink = true,
                });
            }
            Lights.Add(new Light { D = c.D + 2, X = x, Y = c.Y + 1, P = 3.5, Life = 0.5, Max = 0.5, C = new[] { 0.6, 0.45, 1 } });
            ShakeNear(c, 0.3);
            foreach (var o in Cars)
            {
                if (o == c || o.Falling > 0 || o.Crash > 0 || o.Inv > 0 || o.Shielded) continue;
                var dd = Math.Abs(o.D - c.D);
                if (dd < 9) Wreck(o, c);
                else if (dd < 24)
                {
                    o.SpinT = 0.8;
                    o.Speed *= 0.75;
                    if (o.Player >= 0) Say(o, "SPUN");
                }
            }
        }
        else if (k == "rocket")
        {
            Car? tgt = null;
            foreach (var o in Cars)
                if (o != c && o.Falling <= 0 && o.Crash <= 0 && !o.Finished && o.D > c.D + 4 && o.D < c.D + 220 && (tgt == null || o.D < tgt.D)) tgt = o;
            Rockets.Add(new Rocket { D = c.D + 3, X = x, Y = c.Y + 1, Owner = c, Tgt = tgt, V = c.Speed + 38 });
        }
    }

    private void UpdateRockets()
    {
        foreach (var r in Rockets)
        {
            r.T += DT;
            r.D += r.V * DT;
            var t = r.Tgt;
            if (t != null && t.Crash <= 0 && t.Falling <= 0)
            {
                r.X += Clamp(CX(t) - r.X, -12 * DT, 12 * DT);
                r.Y += Clamp(t.Y + 0.8 - r.Y, -10 * DT, 10 * DT);
                if (Math.Abs(t.D + 2 - r.D) < 2.5 && Math.Abs(CX(t) - r.X) < 1.8)
                {
                    r.Dead = true;
                    Burst(r.D, r.X, r.Y, new double[] { 255, 200, 90 }, 14, 7, 0.5, 2);
                    if (t.Shielded)
                    {
                        Lights.Add(new Light { D = r.D, X = r.X, Y = r.Y, P = 2, Life = 0.3, Max = 0.3 });
                        if (t.Player >= 0) Say(t, "BLOCKED");
                        Emit(Ev.Blocked, t);
                    }
                    else Wreck(t, r.Owner);
                }
            }
            else r.Y += 2 * DT;
            if ((Frame & 1) == 0)
            {
                Debris.Add(new Debris { D = r.D - 1, X = r.X, Y = r.Y, Vy = 0.5, Life = 0.6, Max = 0.6, Size = 0.7, C = Smoke, Shrink = true });
                Debris.Add(new Debris { D = r.D - 0.5, X = r.X, Y = r.Y, Life = 0.15, Max = 0.15, Size = 0.6, C = Flame, E = 2, Shrink = true });
            }
            if (r.T > 3.5 && !r.Dead)
            {
                r.Dead = true;
                Burst(r.D, r.X, r.Y, new double[] { 255, 170, 60 }, 12, 6, 0.6, 2);
            }
        }
        Rockets.RemoveAll(r => r.Dead);
    }

    private static readonly double[] Smoke = { 80, 74, 90 }, Flame = { 255, 150, 50 };

    public void Wreck(Car c, Car? by)
    {
        c.Crash = 1.5;
        c.Boom = false;
        c.Vy = 8 + Rnd() * 4;
        c.SpinV = (Rnd() < 0.5 ? -1 : 1) * (9 + Rnd() * 5);
        c.Vx = (by != null ? (c.X > by.X ? 1 : -1) : (Rnd() < 0.5 ? 1 : -1)) * 1.3;
        c.Drift = false;
        c.BoostT = 0;
        c.Air = true;
        c.Wrecks++;
        Emit(Ev.Wreck, c);
        if (by != null)
        {
            by.Chain = Tm - (by.LastTD ?? -9) < 4 ? Math.Max(1, by.Chain) + 1 : 1;
            by.LastTD = Tm;
            by.Speed *= 0.9;
            by.Takedowns++;
            by.Nitro = Math.Min(1, by.Nitro + 0.3 + 0.15 * (by.Chain - 1));
            if (by.Player >= 0) Say(by, by.Chain >= 3 ? "TRIPLE!" : by.Chain == 2 ? "DOUBLE!" : "TAKEDOWN");
            Emit(Ev.Takedown, by, by.Chain);
            // 1P: a slow-motion side camera on the victim while the car drives itself
            if (by.Player >= 0 && Players == 1 && TCam == null && !by.Finished)
            {
                TCam = new TakedownCam { V = c, T = 0.85, Side = Rnd() < 0.5 ? -1 : 1 };
                Slow = Math.Max(Slow, 0.85);
            }
        }
        if (c.Player >= 0)
        {
            Say(c, "WRECKED");
            if (Players == 1) Slow = 0.7;
        }
        var x = CX(c);
        Burst(c.D + 2, x, c.Y + 0.8, c.Color, 8, 7, 1.4, 0);
        Burst(c.D + 2, x, c.Y + 1, new double[] { 150, 185, 235 }, 6, 6, 1.0, 0);
        Burst(c.D + 1, x, c.Y + 0.5, new double[] { 255, 210, 120 }, 10, 5, 0.4, 1.8);
        Lights.Add(new Light { D = c.D + 2, X = x, Y = c.Y + 1, P = 2.2, Life = 0.3, Max = 0.3 });
        ShakeNear(c, 0.35);
    }

    private void Explode(Car c, double size)
    {
        var x = CX(c);
        Burst(c.D + 2, x, c.Y + 0.6, new double[] { 255, 170, 60 }, (int)Math.Round(16 * size), 8 * size, 0.7, 2.2);
        Burst(c.D + 2, x, c.Y + 0.6, new double[] { 255, 90, 30 }, (int)Math.Round(10 * size), 5 * size, 0.9, 2.0);
        Burst(c.D + 2, x, c.Y + 1.2, new double[] { 70, 62, 80 }, (int)Math.Round(8 * size), 4, 1.4, 0);
        Lights.Add(new Light { D = c.D + 2, X = x, Y = c.Y + 1, P = 4 * size, Life = 0.7, Max = 0.7 });
        ShakeNear(c, 0.4 * size);
        for (var i = 0; i < Views.Length; i++)
            if (Cars[i] == c) Views[i].Flash = 0.22;
        Emit(Ev.Explode, c);
    }

    private void ShakeNear(Car c, double t)
    {
        for (var i = 0; i < Views.Length; i++)
            if (Math.Abs(c.D - Cars[i].D) < 40) Views[i].Shake = Math.Max(Views[i].Shake, t);
    }

    // ---------------------------------------------------------------- jet and sky traffic

    // Now and then a jet comes in low from behind, overtakes the field along the highway and climbs away.
    private void UpdateJet(List<Car> humans)
    {
        if (Phase != RacePhase.Race) return;
        JetT -= DT;
        if (Jet == null && JetT <= 0)
        {
            var back = humans.Min(c => c.D);
            Jet = new Jet { D = back - 45, X = (Hash(Frame * 0.37) - 0.5) * 6, Y = T.BaseY(back - 45) + 12 };
            JetT = 22 + Hash(Frame * 1.3) * 10;
        }
        var j = Jet;
        if (j == null) return;
        j.T += DT;
        j.D += (VMAX + 30) * DT;
        var alt = 12 + Math.Pow(Math.Max(0, j.T - 2.4), 2) * 1.4;
        j.Y += (T.BaseY(j.D) + alt - j.Y) * 0.05;
        foreach (var v in Views)
            if (Math.Abs(j.D - v.CamD) < 9) v.Rumble = Math.Max(v.Rumble, 0.2);
        if (!j.Passed && humans.Any(h => Math.Abs(j.D - h.D) < 12))
        {
            j.Passed = true;
            EmitAt(Ev.Jet, j.D);
        }
        if (j.T > 14) Jet = null;
    }

    // Neon Strait and Island Run: a blimp with a scrolling LED sign. Stormline: a helicopter that keeps a searchlight on the leading player.
    private void UpdateSky()
    {
        SkyObjs ??= T.Sky.Select(o => new SkyObj
        {
            Kind = o.Kind, D = o.Kind == "blimp" ? o.Seg * SEG : 80, X = o.X, Y = o.Y != 0 ? o.Y : 14, Base = o.Seg * SEG, Bx = o.X,
        }).ToList();
        var lead = Cars[0];
        foreach (var c in Cars)
            if (c.Player >= 0 && c.D > lead.D) lead = c;
        foreach (var o in SkyObjs)
        {
            if (o.Kind == "blimp")
            {
                var lap = Math.Max(0, Math.Floor((lead.D - o.Base + T.Len / 2) / T.Len));
                o.D = o.Base + lap * T.Len;
                o.X = o.Bx + Math.Sin(Tm * 0.1) * 4;
                o.Y = 24 + Math.Sin(Tm * 0.3);
                var leader = Cars[0];
                foreach (var c in Cars)
                    if ((c.Place == 0 ? 9 : c.Place) < (leader.Place == 0 ? 9 : leader.Place)) leader = c;
                o.Msg = "   BREAKAWAY   " + (leader.Player >= 0 ? leader.Name + " LEADS" : "LAP " + Math.Min(LAPS, (int)Math.Floor(Math.Max(0, lead.D) / T.Len) + 1) + " OF " + LAPS) + "   ";
            }
            else
            {
                var td = lead.D + 38 + Math.Sin(Tm * 0.4) * 8;
                o.D += (td - o.D) * Math.Min(1, DT * 1.5);
                o.X = Math.Sin(Tm * 0.27) * 6;
                o.Y = T.BaseY(o.D) + 12 + Math.Sin(Tm * 0.9) * 0.6;
                o.Spot = lead;
                if (Phase != RacePhase.Pick && lead.Falling <= 0)
                    Lights.Add(new Light { D = lead.D + 2, X = CX(lead), Y = lead.Y + 0.6, P = 0.9, R = 3, Life = DT * 1.5, Max = DT * 1.5, C = new[] { 0.85, 0.9, 1 } });
            }
        }
    }
}
