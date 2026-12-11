using System.Diagnostics;
using System.Numerics;
using Core;
using Core.Effects;
using Core.Scores;
using Core.Sounds;

namespace Round42;

public sealed partial class Round42Game : IPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    private enum Phase { Title, Approach, Combat, Warp, Cleared, Won, Lost }
    private const int LastRound = 42;
    private const double StepMs = 1000.0 / 30;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Starfield stars = new(42, seed: 42);
    private readonly Particles debris = new(0.025f, 120);
    private readonly List<Alien> fleet = new();
    private readonly List<Shot> shots = new();
    private Phase phase = Phase.Title;
    private int round, age, frame, lives = 3, charges, invulnerable, reload;
    private int nextExtraLife = 7500;
    private float orbit;
    private Vector2 ship = new(32, 49);
    private Vector2 beamStart, beamEnd;
    private int beamTime;
    private double previousMs, remainder;
    private JoystickDirection stick;
    private bool firing, blueHeld, pulsePending;
    private bool IsWarp => round % 4 == 0;
    private bool IsBoss => round is 13 or 27 or LastRound;

    public int FinalScore { get; private set; }
    public string HighScoreKey => "round42-1p";
    public string HighScoreTitle => "ROUND 42";
    public GameOverState State { get; private set; }

    public void HandleInput(IPlayerConsole console)
    {
        stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        firing = buttons.IsGreenPushed();
        if (phase == Phase.Combat && buttons.IsBluePushed() && !blueHeld) pulsePending = true;
        blueHeld = buttons.IsBluePushed();
        if (phase == Phase.Title && firing) StartRound();
        console.LightButtons(false, phase is Phase.Title or Phase.Combat,
            phase == Phase.Combat && charges > 0, true);
    }

    public void Update()
    {
        var now = clock.Elapsed.TotalMilliseconds;
        var elapsed = now - previousMs;
        previousMs = now;
        // The cabinet pause screen owns the loop while open. Drop its elapsed time.
        remainder += elapsed > 250 ? StepMs : elapsed;
        while (remainder >= StepMs)
        {
            remainder -= StepMs;
            Step();
        }
    }

    private void Enter(Phase next)
    {
        phase = next;
        age = 0;
        pulsePending = false;
    }

    private void StartRound()
    {
        round++;
        charges++;
        shots.Clear();
        fleet.Clear();
        gates.Clear();
        ship = new(32, 49);
        reload = invulnerable = beamTime = 0;
        gunner = null;
        laserX = -1;
        exitRetryAt = -1;
        orbit = 0;
        stars.Speed = IsWarp ? 2.4f : 0.35f;
        if (!IsWarp) BuildFleet();
        Enter(Phase.Approach);
    }

    private void Step()
    {
        frame++;
        age++;
        stars.Update();
        debris.Update();
        if (beamTime > 0) beamTime--;
        if (invulnerable > 0) invulnerable--;

        switch (phase)
        {
            case Phase.Approach:
                if (age >= 40) Enter(IsWarp ? Phase.Warp : Phase.Combat);
                break;
            case Phase.Combat:
                MoveShip();
                FlyFleet();
                if (phase != Phase.Combat) break;
                if (pulsePending) FirePhasor();
                pulsePending = false;
                if (reload > 0) reload--;
                if (firing && reload == 0)
                {
                    shots.Add(new Shot(ship - new Vector2(0, 4), new(0, -2.5f), true));
                    reload = 5;
                    Sfx.PlayVaried(Sfx.Shoot, 0.5f);
                }
                MoveShots();
                if (phase == Phase.Combat && fleet.Count == 0) ClearRound();
                break;
            case Phase.Warp:
                MoveShip();
                FlyWarp();
                break;
            case Phase.Cleared:
                if (age >= 32) StartRound();
                break;
            case Phase.Won:
            case Phase.Lost:
                if (age >= 84) State = phase == Phase.Won ? GameOverState.Player1Wins : GameOverState.EndOfGame;
                break;
        }
    }

    private void MoveShip()
    {
        var motion = new Vector2((stick.IsRight() ? 1 : 0) - (stick.IsLeft() ? 1 : 0),
            (stick.IsDown() ? 1 : 0) - (stick.IsUp() ? 1 : 0));
        if (motion != Vector2.Zero) ship += Vector2.Normalize(motion) * 1.45f;
        ship = Vector2.Clamp(ship, new(3, phase == Phase.Warp ? 35 : 12), new(60, 53));
    }

    private void ClearRound()
    {
        shots.Clear();
        Award(100 + round * 10);
        Sfx.Play(round == LastRound ? Sfx.BigClear : Sfx.Clear);
        Enter(round == LastRound ? Phase.Won : Phase.Cleared);
    }

    private void Award(int points)
    {
        FinalScore += points;
        while (FinalScore >= nextExtraLife)
        {
            nextExtraLife += 7500;
            lives++;
            charges++;
            Sfx.Play(Sfx.ExtraLife);
        }
    }

    private void HitShip()
    {
        if (invulnerable > 0 || lives == 0) return;
        debris.Shatter((int)ship.X - 2, (int)ship.Y - 2, 5, 4, Ice);
        lives--;
        Sfx.Play(lives == 0 ? Sfx.Die : Sfx.Hurt);
        if (lives == 0)
        {
            Enter(Phase.Lost);
            return;
        }
        ship = new(32, 49);
        invulnerable = 65;
    }

    private void FirePhasor()
    {
        if (charges == 0 || fleet.Count == 0) return;
        var target = fleet.MinBy(a => Vector2.DistanceSquared(ship, a.Pos))!;
        charges--;
        beamStart = ship;
        beamEnd = target.Pos;
        beamTime = 8;
        Sfx.Play(Sfx.Zap);
        Damage(target, IsBoss ? 5 : target.Hp);
    }

    private sealed class Shot
    {
        public Vector2 Pos;
        public readonly Vector2 Velocity;
        public readonly bool Friendly;
        public Shot(Vector2 pos, Vector2 velocity, bool friendly = false)
            => (Pos, Velocity, Friendly) = (pos, velocity, friendly);
    }

    private void MoveShots()
    {
        for (int i = shots.Count - 1; i >= 0; i--)
        {
            var s = shots[i];
            var old = s.Pos;
            s.Pos += s.Velocity;
            if (s.Friendly)
            {
                // Sweep the bolt's vertical travel so a thin target cannot slip between samples.
                for (int j = fleet.Count - 1; j >= 0; j--)
                {
                    var a = fleet[j];
                    var half = IsBoss ? new Vector2(7, 4) : new Vector2(2.5f, 2);
                    if (MathF.Abs(a.Pos.X - s.Pos.X) > half.X ||
                        a.Pos.Y + half.Y < s.Pos.Y || a.Pos.Y - half.Y > old.Y) continue;
                    Damage(a, 1);
                    shots.RemoveAt(i);
                    break;
                }
            }
            else if (Vector2.DistanceSquared(ship, s.Pos) < 5)
            {
                shots.RemoveAt(i);
                HitShip();
                if (phase == Phase.Lost) return;
                continue;
            }

            if (s.Pos.X is < 0 or > 63 || s.Pos.Y is < 7 or > 56)
                shots.Remove(s);
        }
    }

    private void Damage(Alien alien, int amount)
    {
        alien.Flash = 4;
        alien.Hp -= amount;
        if (alien.Hp > 0) { Sfx.PlayVaried(Sfx.Hit, 0.5f); return; }
        Sfx.PlayVaried(IsBoss ? Sfx.BigExplosion : Sfx.Pop, 0.7f);
        debris.Shatter((int)alien.Pos.X - 2, (int)alien.Pos.Y - 2,
            IsBoss ? 9 : 5, IsBoss ? 6 : 4, AlienColor(alien));
        if (gunner == alien) gunner = null;
        fleet.Remove(alien);
        Award(IsBoss ? 900 : 65 + 15 * alien.Kind);
    }
}
