using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Sounds;

namespace RicochetTanks;

public sealed partial class RicochetTanksGame : IDuoPlayableGameElement, IOwnButtonLights, IClockTimed
{
    private const int TickRate = 60;
    private const int WinningScore = 5;
    private const int RoundBreak = 72;
    private readonly Arena arena = new();
    private readonly Tank[] tanks = { new(), new() };
    private readonly Func<double> milliseconds;
    private double previous, accumulated;
    private int breakLeft;
    public GameOverState State { get; private set; }

    public RicochetTanksGame() : this(() => Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency)) { }

    public RicochetTanksGame(Func<double> milliseconds)
    {
        this.milliseconds = milliseconds;
        previous = milliseconds();
        StartRound();
    }

    private sealed class Tank
    {
        internal Point Center, Aim, Stick;
        internal double Travel;
        internal int Score;
        internal bool TriggerHeld, Fire, Hit;
        internal bool? RedLight;
        internal Shell? Shot;

        internal void Reset(Point spawn, int facingY)
        {
            Center = spawn;
            Aim = new Point(0, facingY);
            Shot = null;
            Fire = Hit = false;
            Travel = 0;
        }
    }

    private sealed class Shell
    {
        internal Point Position, Direction;
        internal double Travel;
        internal bool Bounced;
    }

    private void StartRound()
    {
        arena.Broken = 0;
        tanks[0].Reset(new Point(18, 52), -1);
        tanks[1].Reset(new Point(45, 11), 1);
    }

    public void HandleInput(IPlayerConsole console) => Read(tanks[0], console, 1);
    public void Handle2PInput(IPlayerConsole console) => Read(tanks[1], console, -1);

    private void Read(Tank tank, IPlayerConsole console, int orientation)
    {
        var stick = console.ReadJoystick();
        int x = Convert.ToInt32(stick.IsRight()) - Convert.ToInt32(stick.IsLeft());
        int y = Convert.ToInt32(stick.IsDown()) - Convert.ToInt32(stick.IsUp());
        tank.Stick = new Point(x * orientation, y * orientation);
        bool ready = breakLeft == 0 && State == GameOverState.None && tank.Shot == null;
        bool pressed = (console.ReadButtons() & Buttons.Red) != 0;
        if (ready && pressed && !tank.TriggerHeld) tank.Fire = true;
        tank.TriggerHeld = pressed;
        if (tank.RedLight != ready)
        {
            console.LightButtons(ready, false, false, false);
            tank.RedLight = ready;
        }
    }

    public void Update()
    {
        const double step = 1000.0 / TickRate;
        double now = milliseconds();
        double elapsed = now - previous;
        previous = now;
        if (elapsed > 250) // The runner suspends Update on the pause screen.
        {
            elapsed = step;
            foreach (var tank in tanks) tank.RedLight = null;
        }
        accumulated += Math.Max(0, elapsed);
        while (accumulated + 0.000001 >= step && State == GameOverState.None)
        {
            accumulated -= step;
            Tick();
        }
    }

    private void Tick()
    {
        if (breakLeft > 0)
        {
            if (--breakLeft == 0)
            {
                if (tanks[0].Score == WinningScore) State = GameOverState.Player1Wins;
                else if (tanks[1].Score == WinningScore) State = GameOverState.Player2Wins;
                else StartRound();
            }
            return;
        }

        Point first = NextCenter(tanks[0]), second = NextCenter(tanks[1]);
        if (Math.Abs(first.X - second.X) > 4 || Math.Abs(first.Y - second.Y) > 4)
        {
            tanks[0].Center = first;
            tanks[1].Center = second;
        }

        int broken = 0;
        foreach (var tank in tanks)
        {
            if (tank.Fire && tank.Shot == null)
            {
                tank.Shot = new Shell { Position = tank.Center, Direction = tank.Aim };
                Sfx.Play(Sfx.HeavyShot, 0.6f);
            }
            tank.Fire = false;
            if (tank.Shot != null) AdvanceShot(tank, ref broken);
        }
        // Resolve both shots against the same walls and tanks, including simultaneous hits.
        arena.Broken |= broken;
        if (!tanks[0].Hit && !tanks[1].Hit) return;
        Sfx.Play(Sfx.BigExplosion, 0.8f);
        if (!tanks[0].Hit) { tanks[0].Score++; Sfx.Play(Sfx.Score, 0.7f); }
        if (!tanks[1].Hit) { tanks[1].Score++; Sfx.Play(Sfx.Score, 0.7f); }
        breakLeft = RoundBreak;
    }

    private static double StepDistance(Point direction) =>
        direction.X != 0 && direction.Y != 0 ? Math.Sqrt(2) : 1;

    private Point NextCenter(Tank tank)
    {
        Point d = tank.Stick;
        if (d == Point.Empty)
        {
            tank.Travel = 0;
            return tank.Center;
        }

        tank.Aim = d;
        tank.Travel += 18.0 / TickRate;
        double distance = StepDistance(d);
        if (tank.Travel < distance) return tank.Center;
        tank.Travel -= distance;
        Point p = tank.Center;
        Point goal = new(p.X + d.X, p.Y + d.Y);
        if (!arena.Fits(goal)) return p;
        if (d.X != 0 && d.Y != 0 &&
            (!arena.Fits(new Point(goal.X, p.Y)) || !arena.Fits(new Point(p.X, goal.Y)))) return p;
        return goal;
    }

    private bool HitTank(Tank owner, Shell shot)
    {
        foreach (var target in tanks)
        {
            if (target == owner && !shot.Bounced) continue;
            if (Math.Abs(shot.Position.X - target.Center.X) <= 2 &&
                Math.Abs(shot.Position.Y - target.Center.Y) <= 2)
            {
                target.Hit = true;
                return true;
            }
        }
        return false;
    }

    private void AdvanceShot(Tank owner, ref int broken)
    {
        var shot = owner.Shot!;
        if (HitTank(owner, shot))
        {
            owner.Shot = null;
            return;
        }
        shot.Travel += 54.0 / TickRate;
        double distance = StepDistance(shot.Direction);
        if (shot.Travel < distance) return;
        shot.Travel -= distance;
        int x = shot.Position.X, y = shot.Position.Y;
        int dx = shot.Direction.X, dy = shot.Direction.Y;
        int across = arena.At(x + dx, y), along = arena.At(x, y + dy);
        int ahead = arena.At(x + dx, y + dy);
        if (across != 0 || along != 0 || ahead != 0)
        {
            int brick = Math.Max(0, across) | Math.Max(0, along);
            if (across == 0 && along == 0) brick = Math.Max(0, ahead);
            if (brick != 0 || shot.Bounced)
            {
                broken |= brick;
                Sfx.Play(brick != 0 ? Sfx.Break : Sfx.Thud, brick != 0 ? 1 : 0.5f);
                owner.Shot = null;
                return;
            }
            bool corner = across == 0 && along == 0;
            shot.Direction = new Point(across != 0 || corner ? -dx : dx, along != 0 || corner ? -dy : dy);
            shot.Bounced = true;
            Sfx.Play(Sfx.Bounce, 0.9f);
            return;
        }
        shot.Position = new Point(x + dx, y + dy);
        if (HitTank(owner, shot)) owner.Shot = null;
    }
}
