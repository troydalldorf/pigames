using System.Drawing;
using Core.Display;

namespace Crossdeck.Bits;

/// <summary>
/// Draws a run. Every seat's things are drawn in that seat's own frame (the far seat's turned 180°),
/// so each player reads their cards, bar and menus the right way up from where they sit. In a fight:
/// rows 0-13 the far hand, 15-20 its bar, 21-25 moves aimed at it, 26-37 the monsters, 38-42 moves
/// aimed at the near seat, 43-48 its bar and 50-63 its hand. Menus split the panel into two halves.
/// </summary>
public sealed class View
{
    private readonly Canvas c = new();
    private readonly Random rnd;
    private int t;

    private sealed class Shot { public float X0, Y0, X1, Y1; public int T0, Dur; public Col C; public CardRef? Card; public bool F0, F1; public Col Frame; }
    private sealed class Part { public float X, Y, Vx, Vy, Life, Max; public Col C; }
    private sealed class Pop { public float X, Y; public string S = ""; public Col C; public bool F; public int T0, Life = 54; }
    private sealed class Ghost { public MonsterDef Def = null!; public int X, T0; }

    private readonly List<Shot> shots = new();
    private readonly List<Part> parts = new();
    private readonly List<Pop> pops = new();
    private readonly List<Ghost> ghosts = new();
    private readonly Dictionary<int, float> shownHp = new();
    private readonly Dictionary<int, int> flashAt = new(), lungeAt = new(), lungeDir = new(), spawnAt = new();
    private readonly float[] heroHp = { -1, -1 };
    private readonly int[] heroFlash = { -100, -100 };
    private string banner = "";
    private Col bannerCol;
    private int bannerAt = -1000;

    public View(Random rnd) => this.rnd = rnd;

    /// <summary>The last frame's mean brightness (0-255), for the sim's power check.</summary>
    public float Mean { get; private set; }

    // ---------- Geometry ----------

    public static int HandX(int i, int n) => 32 - (n * 11 - 2) / 2 + i * 11;
    private static (float X, float Y) Scr(bool f, float x, float y) => f ? (63 - x, 63 - y) : (x, y);
    private static (float X, float Y) BarCentre(int seat) => Scr(seat == 1, 26, 45);
    private static (float X, float Y) MonCentre(Monster m) => (m.Cx, 31);

    // ---------- Events ----------

    public void Tick(Run run, List<Ev> evs)
    {
        t++;
        foreach (var e in evs) OnEvent(run, e);
        for (var i = parts.Count - 1; i >= 0; i--)
        {
            var p = parts[i];
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vx *= 0.9f;
            p.Vy *= 0.9f;
            if (--p.Life <= 0) parts.RemoveAt(i);
        }
        pops.RemoveAll(p => t - p.T0 > p.Life);
        shots.RemoveAll(s => t - s.T0 > s.Dur);
        ghosts.RemoveAll(g => t - g.T0 > 30);
        if (run.Fight is { } f)
        {
            foreach (var m in f.Mons)
            {
                if (!shownHp.TryGetValue(m.Id, out var s)) s = m.Hp;
                var d = m.Hp - s;
                shownHp[m.Id] = Math.Abs(d) < 0.6f ? m.Hp : s + d * 0.18f + Math.Sign(d) * 0.3f;
            }
        }
        for (var s = 0; s < 2; s++)
        {
            var h = run.Heroes[s];
            if (heroHp[s] < 0) heroHp[s] = h.Hp;
            var d = h.Hp - heroHp[s];
            heroHp[s] = Math.Abs(d) < 0.6f ? h.Hp : heroHp[s] + d * 0.18f + Math.Sign(d) * 0.3f;
        }
    }

    private void Burst(float x, float y, Col col, int n, float speed = 0.9f, int life = 22)
    {
        for (var i = 0; i < n; i++)
        {
            var a = rnd.NextDouble() * Math.PI * 2;
            var sp = (float)(0.2 + rnd.NextDouble()) * speed;
            var l = life / 2 + rnd.Next(life / 2 + 1);
            parts.Add(new Part { X = x, Y = y, Vx = MathF.Cos((float)a) * sp, Vy = MathF.Sin((float)a) * sp, Life = l, Max = l, C = col });
        }
    }

    private void PopAt(float x, float y, string s, Col col, bool f) => pops.Add(new Pop { X = x, Y = y, S = s, C = col, F = f, T0 = t });

    private void Shoot((float X, float Y) from, (float X, float Y) to, Col col, int dur = 8) =>
        shots.Add(new Shot { X0 = from.X, Y0 = from.Y, X1 = to.X, Y1 = to.Y, T0 = t, Dur = dur, C = col });

    private void Banner(string s, Col col)
    {
        banner = s;
        bannerCol = col;
        bannerAt = t;
    }

    private void OnEvent(Run run, Ev e)
    {
        var f = run.Fight;
        switch (e.Kind)
        {
            case EvKind.Play:
            {
                var def = Cards.Get(e.Card!);
                var fl = e.Seat == 1;
                var from = Scr(fl, HandX(e.HandIdx, e.HandCount) + 4, 54);
                var col = Art.KindCol(def.Kind);
                switch (def.Aim)
                {
                    case Aim.Enemy when e.Mon != null: Shoot(from, MonCentre(e.Mon), col); break;
                    case Aim.AllEnemies when f != null:
                        foreach (var m in f.Living) Shoot(from, MonCentre(m), col);
                        break;
                    case Aim.Ally: Shoot(from, BarCentre(1 - e.Seat), col, 12); break;
                    case Aim.Both:
                        Shoot(from, BarCentre(e.Seat), col, 6);
                        Shoot(from, BarCentre(1 - e.Seat), col, 12);
                        break;
                    default: Shoot(from, BarCentre(e.Seat), col, 6); break;
                }
                break;
            }
            case EvKind.HitMon when e.Mon != null:
            {
                var (x, y) = MonCentre(e.Mon);
                flashAt[e.Mon.Id] = t;
                Burst(x, y, e.Tag == "SPIKE" ? Art.Blue : Art.Seat(e.Seat), 7);
                PopAt(x, y - 2, e.V.ToString(), Art.White, e.Seat == 1);
                if (e.Tag is { } tag && tag != "SPIKE") PopAt(x + 7, y + 3, tag, Art.Gold, e.Seat == 1);
                break;
            }
            case EvKind.BurnTick when e.Mon != null:
            {
                var (x, y) = MonCentre(e.Mon);
                flashAt[e.Mon.Id] = t;
                Burst(x, y, Art.Orange, 9);
                PopAt(x, y - 2, e.V.ToString(), Art.Orange, false);
                PopAt(x, y - 2, e.V.ToString(), Art.Orange, true);
                break;
            }
            case EvKind.Burn when e.Mon != null:
                Burst(e.Mon.Cx, 28, Art.Orange, 6, 0.6f);
                break;
            case EvKind.Kill when e.Mon != null:
                ghosts.Add(new Ghost { Def = e.Mon.Def, X = e.Mon.X, T0 = t });
                Burst(e.Mon.Cx, 31, Art.White, 18, 1.4f, 28);
                Burst(e.Mon.Cx, 31, e.Seat >= 0 ? Art.Seat(e.Seat) : Art.Orange, 16, 1.1f, 30);
                break;
            case EvKind.HitHero:
            case EvKind.Blocked:
            {
                var (x, y) = BarCentre(e.Seat);
                heroFlash[e.Seat] = t;
                if (e.Mon != null)
                {
                    lungeAt[e.Mon.Id] = t;
                    lungeDir[e.Mon.Id] = e.Seat == 0 ? 1 : -1;
                }
                if (e.Kind == EvKind.HitHero)
                {
                    Burst(x, y, Art.Red, 9);
                    PopAt(x, y - 3, "-" + e.V, Art.Red, e.Seat == 1);
                }
                else
                {
                    Burst(x, y, Art.Blue, 7);
                    PopAt(x, y - 3, "0", Art.Blue, e.Seat == 1);
                }
                break;
            }
            case EvKind.GainBlock:
            {
                var (x, y) = BarCentre(e.Seat);
                Burst(x + (e.Seat == 0 ? 13 : -13), y, Art.Blue, 6, 0.6f);
                break;
            }
            case EvKind.Down:
                Burst(BarCentre(e.Seat).X, BarCentre(e.Seat).Y, Art.Red, 20, 1.2f, 30);
                PopAt(32, 40, "DOWN!", Art.Red, e.Seat == 1);
                break;
            case EvKind.Revive:
            case EvKind.Heal:
            case EvKind.RestHeal:
                Burst(BarCentre(e.Seat).X, BarCentre(e.Seat).Y, Art.Green, 12, 0.8f);
                break;
            case EvKind.Relay:
            {
                var from = Scr(e.Seat == 1, HandX(e.HandIdx, e.HandCount), 50);
                var to = Scr(e.Seat == 0, 28, 50);
                shots.Add(new Shot { X0 = from.X, Y0 = from.Y, X1 = to.X, Y1 = to.Y, T0 = t, Dur = 26, Card = new CardRef(e.Card!), F0 = e.Seat == 1, F1 = e.Seat == 0, Frame = Art.Seat(e.Seat) });
                break;
            }
            case EvKind.Mark when e.Mon != null:
                Burst(e.Mon.Cx, 31, Art.Gold, 12, 0.9f);
                break;
            case EvKind.Summon when e.Mon != null:
                spawnAt[e.Mon.Id] = t;
                Burst(e.Mon.Cx, 31, Art.Green, 14);
                break;
            case EvKind.Buff when e.Mon != null:
                Burst(e.Mon.Cx, 27, Art.Red, 10, 0.5f);
                PopAt(e.Mon.Cx, 26, "+" + e.V, Art.Red, false);
                PopAt(e.Mon.Cx, 26, "+" + e.V, Art.Red, true);
                break;
            case EvKind.Weaken:
                Burst(BarCentre(e.Seat).X, BarCentre(e.Seat).Y, Art.Purple, 10, 0.7f);
                PopAt(26, 39, "WEAK", Art.Purple, e.Seat == 1);
                if (e.Mon != null) { lungeAt[e.Mon.Id] = t; lungeDir[e.Mon.Id] = e.Seat == 0 ? 1 : -1; }
                break;
            case EvKind.Melt:
                for (var s = 0; s < 2; s++) Burst(BarCentre(s).X, BarCentre(s).Y, Art.Orange, 16, 1.2f);
                Banner("MELT!", Art.Orange);
                break;
            case EvKind.Energy:
                Burst(BarCentre(e.Seat).X + (e.Seat == 0 ? 28 : -28), BarCentre(e.Seat).Y, Art.Gold, 10, 0.6f);
                break;
            case EvKind.MonBlock when e.Mon != null:
                Burst(e.Mon.Cx, 31, Art.Blue, 10, 0.7f);
                break;
            case EvKind.MonHeal when e.Mon != null:
                Burst(e.Mon.Cx, 31, Art.Green, 8, 0.6f);
                PopAt(e.Mon.Cx, 29, "+" + e.V, Art.Green, false);
                PopAt(e.Mon.Cx, 29, "+" + e.V, Art.Green, true);
                break;
            case EvKind.Phase2:
                Banner("ENRAGED", Art.Red);
                break;
            case EvKind.Won when e.Tag == null:
                Banner("CLEAR!", Art.Gold);
                break;
            case EvKind.TieBreak:
                Banner(e.Seat == 0 ? "P1 PICKS" : "P2 PICKS", Art.Seat(e.Seat));
                break;
            case EvKind.TurnStart:
                shownHp.Clear();
                if (f != null) foreach (var m in f.Mons) shownHp[m.Id] = m.Hp;
                break;
        }
    }

    // ---------- The frame ----------

    public void Draw(IDisplay display, Run run)
    {
        c.Clear();
        switch (run.Phase)
        {
            case RPhase.Title: DrawTitle(run); break;
            case RPhase.FloorIntro: DrawFloorIntro(run); break;
            case RPhase.Map:
            case RPhase.Travel: DrawMap(run); break;
            case RPhase.Fight:
            case RPhase.Clear: DrawFight(run); break;
            case RPhase.CharmGet: Halves(s => DrawCharm(run, s)); break;
            case RPhase.Reward: Halves(s => DrawReward(run, s)); break;
            case RPhase.Rest: Halves(s => DrawRest(run, s)); break;
            case RPhase.Shop: Halves(s => DrawShop(run, s)); break;
            case RPhase.Event:
            case RPhase.EventResult: Halves(s => DrawEvent(run, s)); break;
            case RPhase.Won:
            case RPhase.Lost: DrawEnd(run); break;
        }
        DrawFx();
        var sum = 0f;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var k = (y * 64 + x) * 3;
            var col = new Col(c.Px[k], c.Px[k + 1], c.Px[k + 2]).ToColor();
            sum += col.R + col.G + col.B;
            display.SetPixel(x, y, col);
        }
        Mean = sum / (64 * 64 * 3);
    }

    private void Halves(Action<int> draw)
    {
        draw(0);
        draw(1);
        for (var x = 0; x < 64; x++)
        {
            c.Set(x, 31, Art.Dim, false, 0.5f);
            c.Set(x, 32, Art.Dim, false, 0.5f);
        }
    }

    private void DrawFx()
    {
        foreach (var s in shots)
        {
            var q = Math.Min(1f, (t - s.T0) / (float)s.Dur);
            var x = s.X0 + (s.X1 - s.X0) * q;
            var y = s.Y0 + (s.Y1 - s.Y0) * q;
            if (s.Card is { } card)
            {
                var ff = q < 0.5f ? s.F0 : s.F1;
                var (fx, fy) = ff ? (63 - x, 63 - y) : (x, y);
                DrawCard((int)MathF.Round(fx - 4), (int)MathF.Round(fy - 7), card, s.Frame, ff, true, false, -1);
                continue;
            }
            for (var k = 0; k < 4; k++)
            {
                var b = Math.Max(0, q - k * 0.07f);
                c.Add(s.X0 + (s.X1 - s.X0) * b, s.Y0 + (s.Y1 - s.Y0) * b, s.C, 1 - k * 0.22f);
            }
        }
        foreach (var p in parts) c.Add(p.X, p.Y, p.C, Math.Min(1, p.Life / p.Max * 1.6f));
        foreach (var p in pops)
        {
            var a = (t - p.T0) / (float)p.Life;
            var (fx, fy) = p.F ? (63 - p.X, 63 - p.Y) : (p.X, p.Y);
            var w = Canvas.TextW(p.S);
            c.Text((int)MathF.Round(fx - w / 2f), (int)MathF.Round(fy - 2 - a * 6), p.S, p.C, p.F, 1 - a * a);
        }
        if (t - bannerAt < 90 && banner.Length > 0)
        {
            var a = 1 - MathF.Pow((t - bannerAt) / 90f, 3);
            foreach (var fl in new[] { false, true })
            {
                var w = Canvas.TextW(banner) + 6;
                c.Rect(32 - w / 2, 33, w, 7, Col.Black, fl);
                c.TextC(32, 34, banner, bannerCol, fl, a);
            }
        }
    }

    // ---------- Cards ----------

    /// <summary>A 9x14 card (18x28 at z 2): cost pips, an icon coloured by kind, and its number. Upgraded cards have a bright corner.</summary>
    public void DrawCard(int x, int y, CardRef card, Col frame, bool f, bool hi, bool dim, int dynamic, int z = 1, int cost = -1)
    {
        var def = card.Def;
        var k = dim ? 0.35f : 1f;
        var edge = hi ? 1f : 0.45f;
        for (var j = 0; j < 14 * z; j++)
        for (var i = 0; i < 9 * z; i++) c.Set(x + i, y + j, frame[0.06f], f, k);
        for (var i = 0; i < 9 * z; i++) { c.Set(x + i, y, frame, f, k * edge); c.Set(x + i, y + 14 * z - 1, frame, f, k * edge); }
        for (var j = 0; j < 14 * z; j++) { c.Set(x, y + j, frame, f, k * edge); c.Set(x + 9 * z - 1, y + j, frame, f, k * edge); }
        var pips = cost >= 0 ? cost : card.Cost;
        for (var p = 0; p < pips; p++) c.Rect(x + (1 + p * 2) * z, y + z, z, z, Art.Gold, f, k);
        if (pips == 0) c.Rect(x + z, y + z, z, z, Art.Dim, f, k);
        if (card.Up) c.Rect(x + 7 * z, y + z, z, z, Art.White, f, k);
        c.Icon(x + 2 * z, y + 2 * z + 1, def.Icon, Art.KindCol(def.Kind), f, k, z);
        var s = def.Face(card.Up, dynamic);
        if (s.Length > 0) c.Text(x + (9 * z - Canvas.TextW(s) * z) / 2, y + 8 * z, s, Art.White, f, k * 0.95f, z);
    }

    /// <summary>The inspect view: the card at double size and its rules, filling the seat's half.</summary>
    private void DrawInspect(int seat, CardRef card, int dynamic)
    {
        var f = seat == 1;
        var col = Art.Seat(seat);
        c.Rect(0, 32, 64, 32, Col.Black, f);
        for (var x = 0; x < 64; x++) c.Set(x, 32, col, f, 0.5f);
        DrawCard(2, 34, card, col, f, true, false, dynamic, 2);
        c.Text(23, 35, card.Def.Name.Length > 10 ? card.Def.Name[..10] : card.Def.Name, col, f);
        for (var i = 0; i < Math.Min(4, card.Def.Text.Length); i++) c.Text(23, 41 + i * 6, card.Def.Line(i, card.Up), Art.White, f, 0.85f);
    }

    // ---------- Fight ----------

    private void DrawFight(Run run)
    {
        var fight = run.Fight!;
        foreach (var g in ghosts)
        {
            var a = 1 - (t - g.T0) / 30f;
            c.Sprite(g.X, 27, g.Def.Sprite, Art.PalOf(g.Def), false, a * 0.8f, Art.White, 0.5f);
        }
        foreach (var m in fight.Living) DrawMonster(fight, m);
        for (var s = 0; s < 2; s++)
        {
            DrawBar(run, s);
            DrawHand(run, s);
        }
        if (fight.Phase == FPhase.Plan) for (var s = 0; s < 2; s++) DrawAim(run, s);
        for (var s = 0; s < 2; s++)
        {
            var u = run.Ui[s];
            var h = run.Heroes[s];
            if (u.Inspect && h.Hand.Count > 0)
            {
                var card = h.Hand[Math.Clamp(u.Cursor, 0, h.Hand.Count - 1)];
                DrawInspect(s, card, card.Id == "bash" ? h.Block : -1);
            }
        }
    }

    private void DrawMonster(Fight f, Monster m)
    {
        var dy = 0f;
        if (lungeAt.TryGetValue(m.Id, out var la) && t - la < 14) dy = MathF.Sin((t - la) / 14f * MathF.PI) * 3 * lungeDir[m.Id];
        var flash = flashAt.TryGetValue(m.Id, out var fa) && t - fa < 5;
        var spawnK = spawnAt.TryGetValue(m.Id, out var sa) && t - sa < 20 ? (t - sa) / 20f : 1;
        c.Sprite(m.X, (int)MathF.Round(27 + dy), m.Def.Sprite, Art.PalOf(m.Def), false, spawnK, flash ? Art.White : null, flash ? 0.6f : 0);

        // Health under it, block as blue edges, burn as embers above (left), strength as red pips above (right).
        var shown = shownHp.TryGetValue(m.Id, out var sh) ? sh : m.Hp;
        var fill = (int)MathF.Ceiling(m.W * Math.Max(0, shown) / m.Max);
        var real = (int)MathF.Ceiling(m.W * Math.Max(0, m.Hp) / (float)m.Max);
        for (var i = 0; i < m.W; i++)
            c.Set(m.X + i, 37, i < real ? Art.Hp : i < fill ? Art.White : Art.Dim, false, i < real ? 0.8f : i < fill ? 0.7f : 0.4f);
        if (m.Block > 0)
        {
            var k = Math.Min(1, 0.45f + m.Block / 20f);
            for (var j = 28; j <= 36; j++) { c.Set(m.X - 1, j, Art.Blue, false, k); c.Set(m.X + m.W, j, Art.Blue, false, k); }
        }
        for (var i = 0; i < Math.Min(m.Burn, m.W / 2); i++) c.Set(m.X + i, 26, Art.Orange, false, 0.5f + 0.5f * (float)rnd.NextDouble());
        for (var i = 0; i < Math.Min(m.Strength, m.W / 2); i++) c.Set(m.X + m.W - 1 - i, 26, Art.Red, false, 0.8f);
        if (m.Mark >= 0)
        {
            var k = (t / 8) % 2 == 0 ? 1f : 0.45f;
            foreach (var (a, b) in new[] { (-1, 26), (m.W, 26), (-1, 37), (m.W, 37) }) c.Set(m.X + a, b, Art.Seat(m.Mark), false, k);
        }
        if (f.Phase is FPhase.Plan or FPhase.Monsters) DrawIntent(f, m);
    }

    private void DrawIntent(Fight f, Monster m)
    {
        if (m.Next is not { } mv) return;
        var target = f.TargetOf(m);
        var seats = target == -1 ? new[] { 0, 1 } : target == -2 ? new[] { 0, 1 } : new[] { target };
        var (icon, col) = mv.Act switch
        {
            Act.Attack => (mv.Both ? "swords" : "sword", Art.Red),
            Act.Block => ("shield", Art.Blue),
            Act.Buff => ("up", Art.Red),
            Act.Weaken => ("drop", Art.Purple),
            Act.Summon => ("plus", Art.Green),
            Act.Heal => ("heart", Art.Green),
            _ => ("melt", Art.Orange),
        };
        var label = mv.Act switch
        {
            Act.Attack => mv.Hits > 1 ? $"{Fight.HitOf(m)}X{mv.Hits}" : Fight.HitOf(m).ToString(),
            Act.Block or Act.Buff or Act.Heal => mv.V.ToString(),
            Act.Weaken => "",
            _ => "",
        };
        var pulse = 0.7f + 0.3f * MathF.Sin(t / 7f);
        foreach (var s in seats)
        {
            var fl = s == 1;
            var cx = fl ? 63 - m.Cx : m.Cx;
            var w = 5 + (label.Length > 0 ? 1 + Canvas.TextW(label) : 0);
            var x0 = cx - w / 2;
            // Moves that don't hit anyone (block, buff, summon) show dimmer on both sides.
            var k = target == -2 ? 0.55f : pulse;
            c.Icon(x0, 38, icon, col, fl, k);
            if (label.Length > 0) c.Text(x0 + 6, 38, label, Art.White, fl, 0.9f * (target == -2 ? 0.7f : 1));
        }
    }

    private void DrawBar(Run run, int s)
    {
        var h = run.Heroes[s];
        var f = s == 1;
        var col = Art.Seat(s);
        var k = h.Down ? 0.3f : 1f;
        var fight = run.Fight;
        var weak = h.Weak > 0 && (t / 10) % 2 == 0;
        c.Sprite(1, 43, Art.HeroSprite[s], Art.HeroPal[s], f, k, weak ? Art.Purple : null, weak ? 0.6f : 0);
        var hp = h.Hp.ToString().PadLeft(2);
        c.Text(9, 44, hp, h.Hp < 12 ? Art.Red : Art.White, f, k * 0.9f);
        var shown = heroHp[s] < 0 ? h.Hp : heroHp[s];
        var real = (int)MathF.Ceiling(18f * h.Hp / h.MaxHp);
        var lag = (int)MathF.Ceiling(18f * Math.Max(0, shown) / h.MaxHp);
        for (var i = 0; i < 18; i++)
        {
            var on = i < real;
            var hot = !on && i < lag;
            c.Set(17 + i, 45, on ? Art.Hp : hot ? Art.White : Art.Dim, f, on ? k * 0.75f : hot ? 0.6f : 0.4f);
            c.Set(17 + i, 46, on ? Art.Hp : hot ? Art.White : Art.Dim, f, on ? k * 0.4f : hot ? 0.4f : 0.4f);
        }
        if (h.Block > 0)
        {
            c.Icon(37, 44, "shield", h.KeepBlock ? Art.Gold : Art.Blue, f, k);
            c.Text(43, 44, h.Block.ToString(), Art.Blue, f, k);
        }
        if (h.Spikes > 0) c.Set(36, 44, Art.Orange, f);
        if (fight == null || run.Phase != RPhase.Fight) { }
        else if (h.Down) c.Text(49, 44, "DOWN", Art.Red, f, 0.8f);
        else if (h.Ready) c.Text(53, 44, "OK", col, f, 0.6f + 0.4f * MathF.Abs(MathF.Sin(t / 16f)));
        else
            for (var i = 0; i < Math.Max(3, Math.Min(h.Energy, 4)); i++)
                c.Rect(51 + i * 4 - (h.Energy > 3 ? 2 : 0), 45, 2, 2, i < h.Energy ? Art.Gold : Art.Dim, f, i < h.Energy ? 1 : 0.6f);
        if (t - heroFlash[s] < 12)
            for (var i = 0; i < 64; i++) c.Set(i, 43, Art.Red, f, 0.8f * (1 - (t - heroFlash[s]) / 12f));
    }

    private void DrawHand(Run run, int s)
    {
        var h = run.Heroes[s];
        var f = s == 1;
        var u = run.Ui[s];
        var fight = run.Fight!;
        var n = h.Hand.Count;
        var plan = fight.Phase == FPhase.Plan && !h.Ready && !h.Down;
        for (var i = 0; i < n; i++)
        {
            var card = h.Hand[i];
            var sel = plan && i == u.Cursor;
            var cost = fight.CostOf(h, card);
            DrawCard(HandX(i, n), sel ? 48 : 50, card, Art.Seat(s), f, sel && (t / 7) % 3 != 0, cost > h.Energy || !plan, card.Id == "bash" ? h.Block : -1, 1, cost);
        }
    }

    private void DrawAim(Run run, int s)
    {
        var h = run.Heroes[s];
        var u = run.Ui[s];
        var fight = run.Fight!;
        if (h.Ready || h.Down || h.Hand.Count == 0 || (t / 6) % 3 == 0) return;
        var card = h.Hand[Math.Clamp(u.Cursor, 0, h.Hand.Count - 1)];
        var col = Art.Seat(s);
        switch (card.Def.Aim)
        {
            case Aim.Enemy:
            {
                var targets = fight.Targets(s);
                if (targets.Count == 0) return;
                var m = targets[Math.Clamp(u.Target, 0, targets.Count - 1)];
                var o = s;
                for (var i = 0; i < 3; i++)
                {
                    c.Set(m.X - 2 - o + i, 25 + o * 0, col);
                    c.Set(m.X + m.W + 1 + o - i, 25, col);
                    c.Set(m.X - 2 - o + i, 38, col);
                    c.Set(m.X + m.W + 1 + o - i, 38, col);
                }
                for (var j = 0; j < 3; j++)
                {
                    c.Set(m.X - 2 - o, 25 + j, col);
                    c.Set(m.X + m.W + 1 + o, 25 + j, col);
                    c.Set(m.X - 2 - o, 38 - j, col);
                    c.Set(m.X + m.W + 1 + o, 38 - j, col);
                }
                break;
            }
            case Aim.Ally:
                c.Box(0, 42, 64, 8, col, s == 0, 0.7f);
                break;
            case Aim.Both:
                c.Box(0, 42, 64, 8, col, false, 0.6f);
                c.Box(0, 42, 64, 8, col, true, 0.6f);
                break;
            case Aim.AllEnemies:
                foreach (var m in fight.Living) c.Box(m.X - 1, 25, m.W + 2, 14, col, false, 0.4f);
                break;
        }
    }

    // ---------- Map ----------

    private void DrawMap(Run run)
    {
        var map = run.Map;
        for (var col = 0; col < FloorMap.Columns - 1; col++)
            foreach (var nd in map.Cols[col])
                foreach (var j in nd.Next)
                    c.Line(FloorMap.ColX(col) + 3, nd.Y, FloorMap.ColX(col + 1) - 3, map.Cols[col + 1][j].Y, Art.Grey, 0.28f, true);
        (int Col, int Node)? prev = null;
        foreach (var step in run.Trail)
        {
            if (prev is { } p)
                c.Line(FloorMap.ColX(p.Col) + 3, map.Cols[p.Col][p.Node].Y, FloorMap.ColX(step.Col) - 3, map.Cols[step.Col][step.Node].Y, Art.Gold, 0.8f);
            prev = step;
        }
        for (var col = 0; col < FloorMap.Columns; col++)
            for (var i = 0; i < map.Cols[col].Count; i++)
            {
                var nd = map.Cols[col][i];
                var x = FloorMap.ColX(col);
                var past = col < run.Col || (col == run.Col && i != run.Node);
                var k = past ? 0.3f : 1f;
                if (nd.Room == Room.Boss)
                {
                    var pal = new Dictionary<char, Col> { ['X'] = Art.Red };
                    c.Sprite(x - 3, nd.Y - 3, Art.BossIcon, pal, false, 0.55f + 0.45f * MathF.Abs(MathF.Sin(t / 25f)));
                }
                else c.Icon(x - 2, nd.Y - 2, Art.RoomIcon(nd.Room), Art.RoomCol(nd.Room), false, k * (nd.Room == Room.Fight ? 0.7f : 1));
            }
        // Where the party is: travelling along the last leg, or standing on its room.
        if (run.Phase == RPhase.Travel && run.Trail.Count > 0)
        {
            var q = Math.Min(1, run.PhaseTicks / 30f);
            var (tc, tn) = run.Trail[^1];
            float x1 = FloorMap.ColX(tc), y1 = map.Cols[tc][tn].Y;
            float x0 = run.Trail.Count > 1 ? FloorMap.ColX(run.Trail[^2].Col) : x1 - 8, y0 = run.Trail.Count > 1 ? map.Cols[run.Trail[^2].Col][run.Trail[^2].Node].Y : y1;
            var px = x0 + (x1 - x0) * q;
            var py = y0 + (y1 - y0) * q;
            c.Box((int)MathF.Round(px) - 4, (int)MathF.Round(py) - 4, 9, 9, Art.Gold, false, 0.9f);
        }
        else if (run.Col >= 0)
            c.Box(FloorMap.ColX(run.Col) - 4, map.Cols[run.Col][run.Node].Y - 4, 9, 9, Art.Gold, false, 0.5f);

        if (run.Phase == RPhase.Map)
        {
            var opts = run.Options();
            for (var s = 0; s < 2 && opts.Count > 0; s++)
            {
                var u = run.Ui[s];
                var nd = opts[Math.Clamp(u.Cursor, 0, opts.Count - 1)];
                var z = s == 0 ? 9 : 11;
                var o = (z - 1) / 2;
                var voted = u.Vote >= 0;
                var k = voted ? 1f : (t / 8 + s * 3) % 4 == 0 ? 0.2f : 0.85f;
                var x = nd.Room == Room.Boss ? FloorMap.ColX(nd.Col) : FloorMap.ColX(nd.Col);
                c.Box(x - o, nd.Y - o, z, z, Art.Seat(s), false, k);
            }
            if (run.TieTimer > 0)
            {
                var left = 1 - run.TieTimer / (float)Run.TieTicks;
                var w = (int)(64 * left);
                for (var x = 0; x < w; x++) { c.Set(x, 8, Art.Gold, false, 0.6f); c.Set(63 - x, 55, Art.Gold, false, 0.6f); }
            }
        }
        for (var s = 0; s < 2; s++) DrawHud(run, s);
    }

    private void DrawHud(Run run, int s)
    {
        var f = s == 1;
        var h = run.Heroes[s];
        c.Text(1, 58, "$" + run.Gold, Art.Gold, f, 0.8f);
        var hp = h.Down ? "DOWN" : h.Hp + "/" + h.MaxHp;
        c.Icon(62 - Canvas.TextW(hp) - 6, 58, "heart", h.Down ? Art.Grey : Art.Hp, f, 0.7f);
        c.Text(63 - Canvas.TextW(hp), 58, hp, h.Down ? Art.Red : Art.White, f, 0.75f);
        c.TextC(31, 58, "F" + (run.Floor + 1), Art.Grey, f, 0.6f);
    }

    // ---------- Menus (each seat's own half) ----------

    private void Title(int s, string text, Col col) => c.TextC(32, 34, text, col, s == 1);

    private void DrawReward(Run run, int s)
    {
        var f = s == 1;
        var u = run.Ui[s];
        var col = Art.Seat(s);
        Title(s, u.Done ? (u.Pick >= 0 ? "ADDED" : "SKIPPED") : "PICK A CARD", col);
        for (var i = 0; i < u.Offer.Count; i++)
        {
            var sel = i == u.Cursor && !u.Done;
            var chosen = u.Done && i == u.Pick;
            DrawCard(13 + i * 14, sel || chosen ? 40 : 42, new CardRef(u.Offer[i]), col, f, sel ? (t / 7) % 3 != 0 : chosen, u.Done && !chosen, -1);
        }
        c.Text(1, 58, "$" + run.Gold, Art.Gold, f, 0.8f);
        if (!u.Done)
        {
            c.Rect(42, 59, 3, 3, Art.Blue, f, 0.9f);
            c.Text(47, 58, "SKIP", Art.Grey, f, 0.8f);
        }
        if (u.Inspect && !u.Done) DrawInspect(s, new CardRef(u.Offer[u.Cursor]), -1);
    }

    private void DrawPicker(Run run, int s, string title)
    {
        var f = s == 1;
        var u = run.Ui[s];
        var h = run.Heroes[s];
        var list = run.PickList(s);
        var col = Art.Seat(s);
        Title(s, title, col);
        if (list.Count == 0) return;
        // A sliding row of the deck, the chosen card in the middle.
        for (var k = -3; k <= 3; k++)
        {
            var i = u.Pick + k;
            if (i < 0 || i >= list.Count) continue;
            var card = h.Deck[list[i]];
            DrawCard(27 + k * 11, k == 0 ? 40 : 42, card, col, f, k == 0 && (t / 7) % 3 != 0, k != 0, -1);
        }
        var name = h.Deck[list[u.Pick]].Def.Name;
        c.TextC(32, 58, name, Art.White, f, 0.8f);
        if (u.Inspect) DrawInspect(s, h.Deck[list[u.Pick]], -1);
    }

    private void DrawRest(Run run, int s)
    {
        var f = s == 1;
        var u = run.Ui[s];
        var h = run.Heroes[s];
        if (u.Sub == 1)
        {
            DrawPicker(run, s, "UPGRADE");
            return;
        }
        var col = Art.Seat(s);
        Title(s, u.Done ? u.Result : "REST", u.Done ? Art.Green : col);
        var heal = h.MaxHp * (run.Charms.Contains("hearth") ? 45 : 30) / 100;
        string[] labels = { "HEAL", "FORGE" };
        for (var i = 0; i < 2; i++)
        {
            var x = i == 0 ? 16 : 47;
            var sel = i == u.Cursor && !u.Done;
            var k = u.Done ? 0.3f : sel ? 1 : 0.5f;
            c.Icon(x - 5, 41, i == 0 ? "heart" : "anvil", i == 0 ? Art.Hp : Art.Orange, f, k, 2);
            c.TextC(x, 52, labels[i], sel ? col : Art.Grey, f, k);
            if (sel && (t / 8) % 4 != 0) c.Box(x - 8, 39, 16, 19, col, f, 0.6f);
        }
        c.Text(1, 58, "+" + heal, Art.Green, f, u.Cursor == 0 && !u.Done ? 0.8f : 0.3f);
        var hp = h.Hp + "/" + h.MaxHp;
        c.Text(63 - Canvas.TextW(hp), 58, hp, Art.White, f, 0.7f);
    }

    private void DrawShop(Run run, int s)
    {
        var f = s == 1;
        var u = run.Ui[s];
        if (u.Sub == 1)
        {
            DrawPicker(run, s, "REMOVE");
            return;
        }
        var col = Art.Seat(s);
        Title(s, u.Done ? "THANKS" : "SHOP", col);
        for (var slot = 0; slot < Run.ShopSlots; slot++)
        {
            var x = 2 + slot * 10;
            var sel = slot == u.Cursor && !u.Done;
            var y = sel ? 40 : 42;
            var sold = run.ShopSoldOut(s, slot);
            var k = sold || u.Done ? 0.25f : 1;
            var hi = sel && (t / 7) % 3 != 0;
            if (slot < 3) DrawCard(x, y, new CardRef(u.Offer[slot]), col, f, hi, sold || u.Done, -1);
            else
            {
                var frame = slot == 3 ? Art.Gold : slot == 4 ? Art.Hp : Art.Grey;
                c.Rect(x, y, 9, 14, frame[0.06f], f, k);
                c.Box(x, y, 9, 14, frame, f, k * (hi ? 1 : 0.45f));
                var icon = slot == 3 ? (run.ShopCharm != null ? Charms.Get(run.ShopCharm).Icon : "x") : slot == 4 ? "heart" : "x";
                c.Icon(x + 2, y + 4, icon, frame, f, k);
            }
        }
        c.Text(1, 58, "$" + run.Gold, Art.Gold, f, 0.8f);
        if (!u.Done)
        {
            var slot = u.Cursor;
            var price = run.ShopSoldOut(s, slot) ? "SOLD" : "$" + run.ShopPrice(s, slot);
            var afford = !run.ShopSoldOut(s, slot) && run.Gold >= run.ShopPrice(s, slot);
            c.TextC(30, 58, price, afford ? Art.White : Art.Red, f, 0.8f);
            c.Rect(46, 59, 3, 3, Art.Blue, f, 0.9f);
            c.Text(51, 58, "GO", Art.Grey, f, 0.8f);
            if (u.Inspect)
            {
                if (slot < 3) DrawInspect(s, new CardRef(u.Offer[slot]), -1);
                else if (slot == 3 && run.ShopCharm != null) DrawCharmInfo(s, run.ShopCharm, "CHARM $" + Run.CharmPrice);
            }
        }
    }

    private void DrawCharmInfo(int s, string id, string head)
    {
        var f = s == 1;
        var ch = Charms.Get(id);
        c.Rect(0, 32, 64, 32, Col.Black, f);
        c.TextC(32, 34, head, Art.Gold, f, 0.8f);
        c.Icon(2, 40, ch.Icon, Art.Gold, f);
        c.Text(9, 40, ch.Name, Art.White, f);
        for (var i = 0; i < ch.Text.Length && i < 3; i++) c.Text(2, 46 + i * 6, ch.Text[i], Art.White, f, 0.8f);
    }

    private void DrawCharm(Run run, int s)
    {
        if (run.NewCharm == null) return;
        DrawCharmInfo(s, run.NewCharm, "NEW CHARM");
        if (run.Ui[s].Done) c.Text(55, 34, "OK", Art.Seat(s), s == 1, 0.8f);
    }

    private void DrawEvent(Run run, int s)
    {
        var f = s == 1;
        var u = run.Ui[s];
        var e = run.Event!;
        var col = Art.Seat(s);
        Title(s, e.Name, Art.Gold);
        if (run.Phase == RPhase.EventResult)
        {
            c.TextC(32, 46, u.Result, u.Result == "NOTHING" ? Art.Grey : col, f);
            return;
        }
        for (var i = 0; i < e.Text.Length && i < 3; i++) c.Text(2, 40 + i * 6, e.Text[i], Art.White, f, 0.8f);
        for (var i = 0; i < 2; i++)
        {
            var x = i == 0 ? 16 : 47;
            var sel = i == u.Cursor;
            var chosen = u.Done && i == u.Pick;
            var k = u.Done ? (chosen ? 1 : 0.25f) : sel ? 1 : 0.45f;
            c.TextC(x, 58, e.Options[i], sel || chosen ? col : Art.Grey, f, k);
            if ((sel && !u.Done && (t / 8) % 4 != 0) || chosen) c.Box(x - 13, 56, 27, 8, col, f, 0.6f);
        }
    }

    private void DrawFloorIntro(Run run)
    {
        foreach (var f in new[] { false, true })
        {
            c.TextC(32, 36, "FLOOR " + (run.Floor + 1), Art.White, f);
            c.TextC(32, 44, run.FloorDef.Name, Art.Gold, f);
            var boss = Monsters.Get(run.FloorDef.Boss);
            if (!f) c.Sprite(24, 51, boss.Sprite, Art.PalOf(boss), false, 0.35f + 0.25f * MathF.Abs(MathF.Sin(t / 30f)));
        }
    }

    private void DrawTitle(Run run)
    {
        var u = run.Ui[0];
        foreach (var f in new[] { false, true })
        {
            c.TextC(32, 35, "CROSSDECK", Art.Gold, f);
            c.TextC(32, 46, "CONTINUE", u.Cursor == 0 ? Art.White : Art.Grey, f, u.Cursor == 0 ? 1 : 0.5f);
            c.TextC(32, 54, "NEW RUN", u.Cursor == 1 ? Art.White : Art.Grey, f, u.Cursor == 1 ? 1 : 0.5f);
            var y = u.Cursor == 0 ? 46 : 54;
            if ((t / 8) % 4 != 0) { c.Set(10, y + 2, Art.Gold, f); c.Set(53, y + 2, Art.Gold, f); }
        }
    }

    private void DrawEnd(Run run)
    {
        var won = run.Phase == RPhase.Won;
        foreach (var f in new[] { false, true })
        {
            c.TextC(32, 36, won ? "VICTORY" : "DEFEATED", won ? Art.Gold : Art.Red, f);
            c.TextC(32, 46, "FLOOR " + (run.Floor + 1), Art.Grey, f, 0.8f);
            c.TextC(32, 54, run.Score.ToString(), Art.White, f);
        }
        if (won && t % 9 == 0) Burst(8 + rnd.Next(48), 8 + rnd.Next(48), rnd.Next(2) == 0 ? Art.Ember : Art.Warden, 14, 1.1f, 30);
    }
}
