using System.Numerics;
using Core;

namespace Round42;

// Attract mode and the built-in pilot. After a few idle seconds on the title the game plays a demo
// of a fleet round, a warp tunnel or the Glass Moth behind a GREEN TO LAUNCH caption; Green starts a
// real game from scratch. The demo never reaches the high-score table.
public sealed partial class Round42Game
{
    private const int AttractAfter = 240, DemoLength = 900;
    private static readonly int[] DemoRounds = { 3, 8, 13 };
    private bool demo, greenHeld;
    private int demoAge, demoIndex;

    public bool InDemo => demo;

    /// <summary>What the built-in pilot would do now: stick, Green held, Blue pressed.</summary>
    public (JoystickDirection Stick, bool Fire, bool Phasor) PilotInput() => Pilot();

    private void StartGame()
    {
        demo = false;
        ResetRun();
        StartRound();
    }

    private void StartDemo()
    {
        ResetRun();
        demo = true;
        demoAge = 0;
        round = DemoRounds[demoIndex++ % DemoRounds.Length] - 1;
        StartRound();
    }

    private void EndDemo()
    {
        demo = false;
        ResetRun();
        Enter(Phase.Title);
    }

    private void ResetRun()
    {
        round = 0;
        lives = 3;
        charges = 0;
        nextExtraLife = 7500;
        FinalScore = 0;
        fleet.Clear();
        shots.Clear();
        gates.Clear();
        gunner = null;
        laserX = -1;
        exitRetryAt = -1;
        ship = new(32, 49);
        invulnerable = reload = 0;
        hitThisRound = false;
        pulsePending = false;
        space.Radial = false;
        space.Sector = 0;
        ClearFx();
    }

    private (JoystickDirection, bool, bool) Pilot()
    {
        float moveX = 0, moveY = ship.Y < 48 ? 1 : ship.Y > 50 ? -1 : 0;
        bool fire = false, pulse = false;
        float Away(float fromX) => ship.X < 7 ? 1 : ship.X > 56 ? -1 : MathF.Sign(ship.X - fromX) is var s && s != 0 ? s : 1;

        if (phase == Phase.Warp)
        {
            var next = gates.Where(g => !g.Passed).OrderByDescending(g => g.Y).FirstOrDefault();
            if (next != null && MathF.Abs(next.Center - ship.X) > 1.2f) moveX = MathF.Sign(next.Center - ship.X);
        }
        else if (phase == Phase.Combat && fleet.Count > 0)
        {
            float? threat = null;
            foreach (var s in shots)
                if (!s.Friendly && MathF.Abs(s.Pos.X - ship.X) < 4.5f && s.Pos.Y < ship.Y + 2 && s.Pos.Y > ship.Y - 22)
                    threat = Away(s.Pos.X);
            foreach (var a in fleet)
                if (a.DiveTime > 0 && MathF.Abs(a.Pos.X - ship.X) < 6 && a.Pos.Y > ship.Y - 14)
                    threat = Away(a.Pos.X);
            if (IsBoss && laserX >= 0 && MathF.Abs(ship.X - laserX) <= 6) threat = Away(laserX);

            var target = IsBoss ? fleet[0]
                : fleet.FirstOrDefault(a => a.DiveTime > 0 && a.Pos.Y < 44) ?? fleet.MaxBy(a => a.Pos.Y)!;
            var dx = target.Pos.X - ship.X;
            if (threat is { } t) moveX = t;
            else if (MathF.Abs(dx) > 1.2f) moveX = MathF.Sign(dx);
            fire = MathF.Abs(dx) < (IsBoss ? 6 : 3);
            pulse = charges > 0 && (IsBoss ? age % 200 == 100
                : fleet.Any(a => a.DiveTime > 0 && Vector2.Distance(a.Pos, ship) < 16));
        }

        var stick = JoystickDirection.None;
        if (moveX < 0) stick |= JoystickDirection.Left;
        if (moveX > 0) stick |= JoystickDirection.Right;
        if (moveY < 0) stick |= JoystickDirection.Up;
        if (moveY > 0) stick |= JoystickDirection.Down;
        return (stick, fire, pulse);
    }
}
