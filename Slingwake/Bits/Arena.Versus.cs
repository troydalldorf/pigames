namespace Slingwake.Bits;

public sealed partial class Arena
{
    public const int HotFuse = 1200, HotReturn = 120, GoalPause = 90;
    /// <summary>Tug's goal lines: the core's centre past one scores.</summary>
    public const float GoalTop = 12, GoalBottom = 52;
    /// <summary>Tug runs three minutes; then the leader wins, or a tie goes to the next goal.</summary>
    public const int TugTicks = 3 * 60 * 60;
    public int VersusTicks { get; private set; }
    public int TugLeft => Math.Max(0, TugTicks - VersusTicks);
    public bool SuddenGoal => Mode == ArenaMode.Tug && TugLeft == 0 && Ships[0].Kills == Ships[1].Kills;

    /// <summary>Tug's ball.</summary>
    public Thing? Core { get; private set; }

    /// <summary>Hot Mine's mine, and the ship it's stuck to (the one who's "it").</summary>
    public Thing? HotMine { get; private set; }
    public int It { get; private set; }
    public int Fuse { get; private set; }
    private int loose, lastLoser;

    /// <summary>Lays out a versus arena: cover, posts, and the mode's toys.</summary>
    public void LoadVersus()
    {
        ClearRoom();
        foreach (var s in Ships) s.Shield = s.ShieldMax;
        switch (Mode)
        {
            case ArenaMode.Duel:
                Things.Add(Make(Kind.Post, 14, 32));
                Things.Add(Make(Kind.Post, 50, 32));
                AddMines(3);
                for (var i = 0; i < 3; i++)
                {
                    var (x, y) = FreeSpot(14);
                    Things.Add(Make(Kind.Junk, x, y));
                }
                break;
            case ArenaMode.Tug:
                Things.Add(Make(Kind.Post, 12, 32));
                Things.Add(Make(Kind.Post, 52, 32));
                Core = Make(Kind.Core, 32, 32);
                Things.Add(Core);
                for (var i = 0; i < 2; i++)
                {
                    var (x, y) = FreeSpot(14);
                    Things.Add(Make(Kind.Junk, x, y));
                }
                break;
            case ArenaMode.HotMine:
                Things.Add(Make(Kind.Post, 14, 32));
                Things.Add(Make(Kind.Post, 50, 32));
                for (var i = 0; i < 2; i++)
                {
                    var (x, y) = FreeSpot(16);
                    Things.Add(Make(Kind.Junk, x, y));
                }
                StartHotRound(random.Next(2));
                break;
        }
    }

    private void StartHotRound(int it)
    {
        var s = Ships[it];
        var m = Make(Kind.Mine, s.X, s.Y + (s.Y > 32 ? -8 : 8));
        m.Hot = true;
        m.Vx = m.Vy = 0;
        Things.Add(m);
        HotMine = m;
        Fuse = HotFuse;
        AttachHot(it);
    }

    private void AttachHot(int id)
    {
        var m = HotMine!;
        foreach (var r in Ropes)
            if (r.B == m)
                r.Gone = true;
        It = id;
        loose = 0;
        m.Flung = 0;
        var s = Ships[id];
        Ropes.Add(new Rope { A = s, B = m, Len = Math.Clamp(Dist(s.X, s.Y, m.X, m.Y), 6, 10), Kind = RopeKind.Tether, Owner = id });
    }

    private void StepVersus()
    {
        if (Over) return;
        if (Pause == 0) VersusTicks++;
        switch (Mode)
        {
            case ArenaMode.Duel:
                if (Tick % 300 == 0 && Things.Count(t => !t.Dead && t.Kind == Kind.Mine) < 2)
                {
                    var (x, y) = FreeSpot(14);
                    var m = Make(Kind.Mine, x, y);
                    m.Spawn = SpawnTicks;
                    Things.Add(m);
                }
                break;
            case ArenaMode.Tug:
                StepTug();
                break;
            case ArenaMode.HotMine:
                StepHot();
                break;
        }
    }

    private void StepTug()
    {
        var c = Core;
        if (c == null) return;
        // Player 1 drives it into the top wall (player 2's side), player 2 into the bottom.
        var scorer = c.Y <= GoalTop ? 0 : c.Y >= GoalBottom ? 1 : -1;
        if (scorer < 0) return;
        Ships[scorer].Kills++;
        Events.Add(new Fx { Kind = FxKind.Goal, X = c.X, Y = c.Y, Owner = scorer, Value = Ships[scorer].Kills });
        DropRopes(c);
        Pause = GoalPause;
    }

    private void StepHot()
    {
        var m = HotMine;
        if (m == null || m.Dead) return;
        Fuse--;
        var beat = Fuse > 600 ? 60 : Fuse > 240 ? 30 : 12;
        if (Fuse % beat == 0) Events.Add(new Fx { Kind = FxKind.Fuse, X = m.X, Y = m.Y, Value = Fuse });
        if (Fuse <= 0)
        {
            var loser = It;
            m.Dead = true;
            DropRopes(m);
            Events.Add(new Fx { Kind = FxKind.Blast, X = m.X, Y = m.Y, Owner = -1, Value = 16 });
            Ships[1 - loser].Kills++;
            Events.Add(new Fx { Kind = FxKind.Goal, X = m.X, Y = m.Y, Owner = 1 - loser, Value = Ships[1 - loser].Kills });
            Events.Add(new Fx { Kind = FxKind.ShipDown, X = Ships[loser].X, Y = Ships[loser].Y, Owner = loser, Value = -1 });
            Ships[loser].Dead = GoalPause;
            lastLoser = loser;
            Pause = GoalPause;
            return;
        }
        var held = Ropes.Any(r => !r.Gone && r.B == m);
        if (held) return;
        loose++;
        // A throw that reaches the rival sticks the mine to them.
        var rival = Ships[1 - It];
        if (rival.Alive && Dist(rival.X, rival.Y, m.X, m.Y) < rival.R + m.R + 0.5f)
        {
            AttachHot(rival.Id);
            m.Vx *= 0.3f;
            m.Vy *= 0.3f;
            Events.Add(new Fx { Kind = FxKind.Tagged, X = m.X, Y = m.Y, Owner = rival.Id });
            return;
        }
        // A miss comes back to the thrower.
        if (loose > HotReturn || (loose > 30 && m.Speed < 0.12f))
        {
            if (Ships[It].Alive)
            {
                AttachHot(It);
                Events.Add(new Fx { Kind = FxKind.Latch, X = m.X, Y = m.Y, Owner = It });
            }
        }
    }

    private void EndPause()
    {
        if (Over) return;
        foreach (var s in Ships)
        {
            DropRopes(s);
            if (s.Dead > 0) s.Dead = 0;
            PlaceHome(s);
            s.Inv = 60;
            s.Shield = s.ShieldMax;
            s.HookHeld = false;
            Events.Add(new Fx { Kind = FxKind.ShipUp, X = s.X, Y = s.Y, Owner = s.Id });
        }
        if (Mode == ArenaMode.Tug && Core != null)
        {
            (Core.X, Core.Y, Core.Vx, Core.Vy) = (32, 32, 0, 0);
        }
        if (Mode == ArenaMode.HotMine)
        {
            Things.RemoveAll(t => t.Kind == Kind.Mine);
            // Whoever lost the round starts holding it.
            StartHotRound(lastLoser);
        }
    }
}
