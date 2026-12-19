using System.Diagnostics;
using System.Numerics;
using Core;
using Core.Effects;
using Core.Scores;
using Core.Sounds;
using Round42.Bits;

namespace Round42;

public sealed partial class Round42Game : IPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    private enum Phase { Title, Approach, Combat, Warp, Cleared, Won, Lost }
    private const int LastRound = 42;
    private const double StepMs = 1000.0 / 30;
    private readonly Func<double> clockMs;
    private readonly Space space = new();
    private readonly Particles debris = new(0.025f, 400);
    private readonly List<Alien> fleet = new();
    private readonly List<Shot> shots = new();
    private Phase phase = Phase.Title;
    private int round, age, frame, lives = 3, charges, invulnerable, reload;
    private int nextExtraLife = 7500;
    private float orbit;
    private Vector2 ship = new(32, 49);
    private readonly MusicLoop music = new();
    private double previousMs, remainder;
    private JoystickDirection stick;
    private bool firing, blueHeld, pulsePending;
    private bool hitThisRound;
    private bool IsWarp => round % 4 == 0;
    private bool IsBoss => round is 13 or 27 or LastRound;

    public Round42Game() : this(null) { }

    /// <param name="clockMs">Milliseconds now; the sims pass their own clock. Null uses a stopwatch.</param>
    public Round42Game(Func<double>? clockMs)
    {
        if (clockMs == null)
        {
            var watch = Stopwatch.StartNew();
            clockMs = () => watch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
    }

    /// <summary>
    /// The two small additions on top of the original rules: double points for a kill mid-dive and
    /// PERFECT +500 for a round without a hit, plus the short hit-stops on big hits. The sim turns
    /// this off to prove that everything else plays exactly as the original did.
    /// </summary>
    public bool Extras { get; init; } = true;

    /// <summary>Lets the built-in pilot fly (the sims use it; attract mode always does).</summary>
    public bool Autopilot { get; set; }

    public int FinalScore { get; private set; }
    public string HighScoreKey => "round42-1p";
    public string HighScoreTitle => "ROUND 42";
    public GameOverState State { get; private set; }
    public int Round => round;
    public int Lives => lives;
    public int Steps { get; private set; }
    public string PhaseName => phase.ToString();

    public void HandleInput(IPlayerConsole console)
    {
        var buttons = console.ReadButtons();
        var green = buttons.IsGreenPushed();
        if (demo)
        {
            console.LightButtons(false, true, false, true);
            if (green && !greenHeld) StartGame();
            greenHeld = green;
            if (demo) (stick, firing, pulsePending) = Pilot();
            return;
        }
        greenHeld = green;
        if (Autopilot && phase != Phase.Title)
        {
            bool pulse;
            (stick, firing, pulse) = Pilot();
            if (phase == Phase.Combat && pulse) pulsePending = true;
        }
        else
        {
            stick = console.ReadJoystick();
            firing = green;
            if (phase == Phase.Combat && buttons.IsBluePushed() && !blueHeld) pulsePending = true;
            blueHeld = buttons.IsBluePushed();
        }
        if (phase == Phase.Title && (firing || Autopilot)) StartRound(); // after a demo the run is already reset
        console.LightButtons(false, phase is Phase.Title or Phase.Combat,
            phase == Phase.Combat && charges > 0, true);
    }

    public void Update()
    {
        var now = clockMs();
        var elapsed = now - previousMs;
        previousMs = now;
        // The cabinet pause screen owns the loop while open. Drop its elapsed time.
        remainder += elapsed > 250 ? StepMs : elapsed;
        while (remainder >= StepMs)
        {
            remainder -= StepMs;
            Steps++;
            // A hit-stop freezes the whole step, effects included, for a beat of weight.
            if (hitStop.Consume()) continue;
            Step();
        }
        PlayMusic();
    }

    /// <summary>Faster through the rounds and for the last few aliens, flat out in the warp tunnels; soft on the title and in the demo.</summary>
    private void PlayMusic()
    {
        if (phase is Phase.Won or Phase.Lost) return;
        var gain = phase == Phase.Title || demo ? 0.35f : 0.6f;
        if (IsBoss) music.Play(Round42Music.Boss, round == LastRound ? 1 : 0, gain);
        else music.Play(Round42Music.Rounds, IsWarp && phase == Phase.Warp ? 3 : Round42Music.Pace(round, phase == Phase.Combat && fleet.Count <= 3), gain);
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
        reload = invulnerable = 0;
        gunner = null;
        laserX = -1;
        exitRetryAt = -1;
        orbit = 0;
        hitThisRound = false;
        space.Sector = (round - 1) / 6;
        space.Radial = IsWarp;
        if (!IsWarp) BuildFleet();
        Enter(Phase.Approach);
        RoundStartFx();
    }

    private void Step()
    {
        frame++;
        age++;
        space.Update();
        debris.Update();
        UpdateFx();
        if (invulnerable > 0) invulnerable--;

        switch (phase)
        {
            case Phase.Title:
                if (age >= AttractAfter) StartDemo();
                break;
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
                    MuzzleFx();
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
                if (demo)
                {
                    if (age >= 60) EndDemo();
                }
                else if (age >= 84) State = phase == Phase.Won ? GameOverState.Player1Wins : GameOverState.EndOfGame;
                break;
        }
        if (demo && phase != Phase.Title && ++demoAge > DemoLength) EndDemo();
    }

    private void MoveShip()
    {
        var motion = new Vector2((stick.IsRight() ? 1 : 0) - (stick.IsLeft() ? 1 : 0),
            (stick.IsDown() ? 1 : 0) - (stick.IsUp() ? 1 : 0));
        var before = ship;
        if (motion != Vector2.Zero) ship += Vector2.Normalize(motion) * 1.45f;
        ship = Vector2.Clamp(ship, new(3, phase == Phase.Warp ? 35 : 12), new(60, 53));
        ExhaustFx(before);
    }

    private void ClearRound()
    {
        shots.Clear();
        Award(100 + round * 10);
        if (Extras && !hitThisRound) Award(500);
        Sfx.Play(round == LastRound ? Sfx.BigClear : Sfx.Clear);
        Enter(round == LastRound ? Phase.Won : Phase.Cleared);
        RoundClearFx(!hitThisRound);
    }

    private void Award(int points)
    {
        FinalScore += points;
        while (FinalScore >= nextExtraLife)
        {
            nextExtraLife += 7500;
            lives++;
            charges++;
            ExtraLifeFx();
            Sfx.Play(Sfx.ExtraLife);
        }
    }

    private void HitShip()
    {
        if (invulnerable > 0 || lives == 0) return;
        debris.Shatter((int)ship.X - 2, (int)ship.Y - 2, 5, 4, Ice);
        hitThisRound = true;
        lives--;
        ShipHitFx(lives == 0);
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
        PhasorFx(target.Pos);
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
                    Damage(a, 1, s.Pos);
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

    private void Damage(Alien alien, int amount, Vector2? at = null)
    {
        alien.Flash = 4;
        alien.Hp -= amount;
        if (alien.Hp > 0)
        {
            ChipFx(at ?? alien.Pos);
            Sfx.PlayVaried(Sfx.Hit, 0.5f);
            return;
        }
        Sfx.PlayVaried(IsBoss ? Sfx.BigExplosion : Sfx.Pop, 0.7f);
        // Bosses get their own death (BossDownFx) instead of the falling box of debris.
        if (!IsBoss) debris.Shatter((int)alien.Pos.X - 2, (int)alien.Pos.Y - 2, 5, 4, AlienColor(alien));
        if (gunner == alien) gunner = null;
        fleet.Remove(alien);
        var diving = alien.DiveTime > 0;
        var points = IsBoss ? 900 : 65 + 15 * alien.Kind;
        if (Extras && diving && !IsBoss) points *= 2;
        Award(points);
        if (IsBoss) BossDownFx(alien);
        else KillFx(alien, points, diving && Extras);
    }
}
