using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;
using Swarmfall.Bits;

namespace Swarmfall;

public enum SwarmfallMode
{
    /// <summary>One player against the waves.</summary>
    Solo,
    /// <summary>Two players from opposite ends, sharing lives and a score.</summary>
    Coop,
    /// <summary>Two players from opposite ends: kills push the swarm towards the rival. Best of three.</summary>
    Versus,
}

/// <summary>
/// Swarmfall: an original swarm shooter for the box. In one-player games your ship flies along the
/// bottom and the swarm marches down from the top. In two-player games player 2 flies along the
/// top, turned round to face the far seat, and the swarm hovers in the middle firing both ways.
///
/// Controls: stick left/right move; Green fires (hold); Blue sets off the nova bomb once 12 kills
/// have charged it; Red raises a shield bubble. Every fifth wave is the Hive Mother.
///
/// Runs in fixed 30-per-second steps timed by a clock, like the other rebuilt games.
/// </summary>
public class SwarmfallGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;
    private const int Cols = 8, SlotW = 7, SlotH = 5;
    private const int EndSteps = 120;
    private const int RoundPause = 110;
    private const float ShotSpeedFine = 2.2f;

    private static readonly Color[] PlayerColors = { Color.FromArgb(40, 224, 224), Color.FromArgb(255, 79, 166) };
    private static readonly Color Gold = Color.FromArgb(255, 196, 0);
    private static readonly Color Red = Color.FromArgb(255, 59, 48);
    private static readonly Color EnemyShot = Color.FromArgb(255, 107, 94);
    private static readonly Color BombColor = Color.FromArgb(217, 168, 255);
    private static readonly Color Shield = Color.FromArgb(143, 215, 255);
    private static readonly Color NovaBlue = Color.FromArgb(38, 103, 217);
    private static readonly Color Empty = Color.FromArgb(28, 28, 42);

    private readonly SwarmfallMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Ship[] ships;
    private readonly List<Enemy> enemies = new();
    private readonly List<Enemy> spawned = new();   // Added after the step's loops are done.
    private readonly List<Shot> shots = new();
    private readonly List<Capsule> capsules = new();
    private readonly Bunkers bunkers = new();
    private Courier? courier;
    private Boss? boss;
    private int bossDyingAt = -1, bossKiller;

    // The swarm's formation.
    private float swarmX, swarmY;
    private int swarmBaseY, swarmDirection = 1, marchCounter, formationSize;
    private float tug;   // Versus: negative pushes the swarm towards player 2, positive towards player 1.

    // The boss's beam: aimed at a column, warned, then fired.
    private int beamX = -1, beamWarnUntil, beamFireUntil, beamFacing;

    // Effects.
    private readonly Particles particles = new(gravity: 0.04f);
    private readonly FloatingText[] pops = { new(), new() };
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly ScreenFlash flash = new();
    private readonly Banner banner = new();
    private string bannerText = "";
    private readonly Afterimage trails = new(0.35f);
    private readonly Starfield stars;
    private readonly List<Ring> blasts = new();
    private Ring? ring;
    // The nova discharges as lightning: a burst from the ship, and a bolt to each enemy the ring kills.
    private const int NovaBoltsMax = 10;
    private RadialLightning? novaBurst;
    private readonly List<Lightning> novaBolts = new();
    private int ringOwner;
    private readonly HashSet<Boss.Segment> ringHitSegments = new();
    private bool ringHitCore;

    private readonly MusicLoop music = new();
    private double lastMs = double.NaN;
    private double accumulatedMs;
    private int step;
    private int teamScore;
    private int teamLives = 5;
    private readonly int[] wins = new int[2];
    private int roundOverAt = -1, roundWinner = -1;
    private int overAt = -1;

    /// <param name="startWave">Tests start later waves, such as a boss.</param>
    public SwarmfallGame(SwarmfallMode mode = SwarmfallMode.Solo, Func<double>? clockMs = null, Random? random = null, int startWave = 1)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        stars = TwoPlayer ? new Starfield(26, 1, 0) : new Starfield(26, 0, 1);
        ships = TwoPlayer
            ? new[] { new Ship { Id = 0, X = 30, Y = 53, Facing = -1 }, new Ship { Id = 1, X = 29, Y = 8, Facing = 1 } }
            : new[] { new Ship { Id = 0, X = 30, Y = 57, Facing = -1 } };
        BuildBunkers();
        Round = 1;
        StartWave(startWave);
    }

    private bool TwoPlayer => mode != SwarmfallMode.Solo;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => mode switch { SwarmfallMode.Coop => "swarmfall-coop", SwarmfallMode.Versus => "swarmfall-versus", _ => "swarmfall-1p" };
    public string HighScoreTitle => mode == SwarmfallMode.Coop ? "SWARMFALL CO-OP" : "SWARMFALL";
    /// <summary>Versus has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => mode switch { SwarmfallMode.Coop => teamScore, SwarmfallMode.Versus => 0, _ => ships[0].Score };

    // Read-only views, for tests and tools.
    public int Wave { get; private set; }
    public int Round { get; private set; }
    public int Steps => step;
    public IReadOnlyList<Ship> Ships => ships;
    public IReadOnlyList<Enemy> Enemies => enemies;
    public IReadOnlyList<Shot> Shots => shots;
    public Boss? CurrentBoss => boss;
    public int BossesBeaten { get; private set; }
    public int Kills { get; private set; }
    /// <summary>Lightning on screen from the last nova: the burst, plus one per bolt to a kill.</summary>
    public int NovaLightning => (novaBurst?.Active == true ? 1 : 0) + novaBolts.Count;
    public int Wins(int player) => wins[player];
    public int TeamScore => teamScore;
    public int TeamLives => teamLives;

    private void BuildBunkers()
    {
        if (TwoPlayer)
        {
            foreach (var x in new[] { 10, 31, 52 })
            {
                bunkers.Add(x, 47, 0);
                bunkers.Add(x, 13, 1, upsideDown: true);
            }
        }
        else
        {
            foreach (var x in new[] { 7, 23, 39, 55 }) bunkers.Add(x, 49, 0);
        }
    }

    // ---------- Waves ----------

    private void StartWave(int wave)
    {
        Wave = wave;
        enemies.Clear();
        shots.RemoveAll(s => s.Owner < 0);
        courier = null;
        beamX = -1;
        foreach (var s in ships) s.HitThisWave = false;

        if (wave % 5 == 0)
        {
            boss = new Boss(wave, middle: TwoPlayer);
            ShowBanner("HIVE MOTHER", 60);
            Sfx.Play(Sfx.Warning);
            return;
        }
        boss = null;
        var rows = TwoPlayer ? 3 : 4;
        swarmBaseY = TwoPlayer ? 22 : 10;
        swarmX = 5;
        swarmY = swarmBaseY;
        swarmDirection = 1;
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < Cols; c++)
                enemies.Add(NewEnemy(KindFor(r, c, rows, wave), c, r));
        formationSize = enemies.Count;
        PlaceFormation();
        ShowBanner(TwoPlayer && mode == SwarmfallMode.Versus && Wave == 1 ? "ROUND " + Round : "WAVE " + wave);
    }

    private static EnemyKind KindFor(int row, int col, int rows, int wave)
    {
        var front = row == rows - 1;
        if (row == 0) return wave >= 2 ? EnemyKind.Shellback : EnemyKind.Drone;
        if (front)
        {
            if (wave >= 3 && col % 3 == 1) return EnemyKind.Diver;
            if (wave >= 7 && col % 2 == 0) return EnemyKind.Shellback;
            return EnemyKind.Drone;
        }
        if (row == 1) return wave >= 4 && col % 2 == 0 ? EnemyKind.Bomber : wave >= 3 && rows == 3 ? EnemyKind.Splitter : EnemyKind.Drone;
        return wave >= 3 ? EnemyKind.Splitter : EnemyKind.Drone;
    }

    private static Enemy NewEnemy(EnemyKind kind, int col, int row) =>
        new() { Kind = kind, Hp = Enemy.HpOf(kind), SlotX = col * SlotW, SlotY = row * SlotH };

    private void PlaceFormation()
    {
        foreach (var e in enemies)
        {
            if (e.State != EnemyState.Formation) continue;
            e.X = swarmX + e.SlotX;
            e.Y = swarmY + e.SlotY;
        }
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(ships[0], console);

    // Player 2 faces the far seat, so their stick is turned round to match the screen.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (TwoPlayer) PlayerInput(ships[1], new PlayerConsoleInversionDecorator(console));
    }

    private void PlayerInput(Ship ship, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        ship.Left = stick.IsLeft();
        ship.Right = stick.IsRight();
        ship.FireHeld = buttons.IsGreenPushed();
        var blue = buttons.IsBluePushed();
        var red = buttons.IsRedPushed();
        if (blue && !ship.BlueWas) ship.PendingNova = true;
        if (red && !ship.RedWas) ship.PendingShield = true;
        ship.BlueWas = blue;
        ship.RedWas = red;

        // Red: shield ready. Green: firing, or blinking slowly in danger. Blue: nova charged.
        // Written only when they change (each write is a slow I2C transfer), or every half second.
        var alive = ship.Alive && overAt < 0;
        var lights = (Red: alive && ship.ShieldCool == 0,
                      Green: alive && (ship.FireHeld || (InDanger(ship) && step % 30 < 15)),
                      Blue: alive && ship.Nova >= Ship.NovaCharge);
        if (lights == ship.LightsShown && step - ship.LightsWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: false);
        ship.LightsShown = lights;
        ship.LightsWrittenAt = step;
    }

    // ---------- Steps ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - StepMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var steps = (int)Math.Round(accumulatedMs / StepMs);
        accumulatedMs -= steps * StepMs;
        for (var i = 0; i < Math.Min(steps, 3); i++) Step();
        PlayMusic();
    }

    /// <summary>The waves' march picks up as the swarm thins and again in danger; the Hive Mother has her own riff.</summary>
    private void PlayMusic()
    {
        if (overAt >= 0 || roundOverAt >= 0) return;
        if (boss != null) music.Play(SwarmfallMusic.Boss, boss.Phase - 1);
        else music.Play(SwarmfallMusic.Waves, ships.Any(InDanger) ? 2 : enemies.Count * 2 <= formationSize ? 1 : 0);
    }

    private void Step()
    {
        step++;
        if (hitStop.Consume()) return;
        particles.Update();
        pops[0].Update();
        pops[1].Update();
        shake.Update();
        flash.Update();
        banner.Update();
        trails.Update();
        foreach (var b in blasts) b.Update();
        blasts.RemoveAll(b => !b.Active);
        novaBurst?.Update();
        if (novaBurst is { Active: false }) novaBurst = null;
        foreach (var b in novaBolts) b.Update();
        novaBolts.RemoveAll(b => !b.Active);
        stars.Speed = 0.2f + Math.Min(Wave, 15) * 0.03f;
        stars.Update();

        if (overAt >= 0)
        {
            if (step - overAt >= EndSteps && State == GameOverState.None)
                State = mode == SwarmfallMode.Versus
                    ? (wins[0] > wins[1] ? GameOverState.Player1Wins : GameOverState.Player2Wins)
                    : GameOverState.EndOfGame;
            return;
        }
        if (roundOverAt >= 0)
        {
            if (step - roundOverAt >= RoundPause) NextRound();
            return;
        }

        foreach (var ship in ships) UpdateShip(ship);

        if (!banner.Active)
        {
            if (boss != null) UpdateBoss();
            else UpdateSwarm();
            UpdateCourier();
        }
        UpdateShots();
        UpdateRing();
        UpdateCapsules();
        CheckEnemyContact();
        CheckInvasion();

        shots.RemoveAll(s => s.Dead || s.Y < -3 || s.Y > 67 || s.X < -3 || s.X > 67);
        enemies.RemoveAll(e => e.Dead);
        enemies.AddRange(spawned);
        spawned.Clear();
        capsules.RemoveAll(c => c.Dead);
        foreach (var e in enemies) if (e.Flash > 0) e.Flash--;

        if (enemies.Count == 0 && boss == null && bossDyingAt < 0 && !banner.Active) WaveCleared();
        CheckEnd();
    }

    private void UpdateShip(Ship ship)
    {
        if (ship.Invulnerable > 0) ship.Invulnerable--;
        if (ship.ShieldSteps > 0) ship.ShieldSteps--;
        if (ship.ShieldCool > 0) ship.ShieldCool--;
        if (ship.Spread > 0) ship.Spread--;
        if (ship.Pierce > 0) ship.Pierce--;
        if (ship.Twin > 0) ship.Twin--;
        if (ship.FireCool > 0) ship.FireCool--;
        if (ship.ComboSteps > 0 && --ship.ComboSteps == 0) ship.Combo = 0;
        var novaPressed = ship.PendingNova;
        var shieldPressed = ship.PendingShield;
        ship.PendingNova = ship.PendingShield = false;
        if (ship.Out) return;
        if (ship.DeadSteps > 0)
        {
            if (--ship.DeadSteps == 0)
            {
                ship.Invulnerable = 90;
                ship.X = 29;
            }
            return;
        }

        // Moves gently for the first few steps of a press, so taps are precise.
        var direction = (ship.Right ? 1 : 0) - (ship.Left ? 1 : 0);
        if (direction != ship.HeldDirection)
        {
            ship.HeldDirection = direction;
            ship.HeldSteps = 0;
        }
        ship.HeldSteps++;
        ship.X = Math.Clamp(ship.X + direction * (ship.HeldSteps <= 3 ? 0.6f : 1.3f), 0, 64 - Ship.Width);

        if (ship.FireHeld && ship.FireCool == 0) Fire(ship);
        if (novaPressed && ship.Nova >= Ship.NovaCharge) Nova(ship);
        if (shieldPressed && ship.ShieldCool == 0)
        {
            ship.ShieldSteps = 45;
            ship.ShieldCool = 240;
        }
    }

    private void Fire(Ship ship)
    {
        var limit = (ship.Spread > 0 ? 6 : 3) + (ship.HasTwin ? 3 : 0);
        if (shots.Count(s => s.Owner == ship.Id) >= limit) return;
        ship.FireCool = 6;
        Sfx.PlayVaried(Sfx.Shoot, 0.5f);
        var y = ship.Facing < 0 ? ship.Y - 1 : ship.Y + 3;
        var vy = ShotSpeedFine * ship.Facing;
        var angles = ship.Spread > 0 ? new[] { -0.5f, 0f, 0.5f } : new[] { 0f };
        foreach (var vx in angles)
            shots.Add(new Shot { X = ship.CentreX, Y = y, Vx = vx, Vy = vy, Owner = ship.Id, Pierce = ship.Pierce > 0 });
        if (ship.HasTwin)
            shots.Add(new Shot { X = ship.PodX + 1, Y = y, Vy = vy, Owner = ship.Id, Pierce = ship.Pierce > 0 });
        for (var i = 0; i < 2; i++)
            particles.Add(ship.CentreX, y, Rand(-0.4f, 0.4f), vy * 0.2f, Color.FromArgb(255, 244, 176), 3);
    }

    private void Nova(Ship ship)
    {
        ship.Nova = 0;
        Sfx.Play(Sfx.BigExplosion, 0.8f);
        ring = new Ring(ship.CentreX, ship.CentreY, 1.6f, 30) { Color = Color.White, AltColor = NovaBlue };
        ringOwner = ship.Id;
        ringHitSegments.Clear();
        ringHitCore = false;
        novaBurst = RadialLightning.Burst(ship.CentreX, ship.CentreY, 30, 10);
        novaBurst.Forks = 3;
        novaBolts.Clear();
        shake.Start(6);
        flash.Start(2, Color.FromArgb(20, 30, 70));
    }

    // ---------- The swarm ----------

    private void UpdateSwarm()
    {
        var formation = enemies.Where(e => e.State == EnemyState.Formation).ToList();
        if (mode == SwarmfallMode.Versus) swarmY = swarmBaseY + Math.Clamp(tug * 0.5f, -12, 12);

        // March sideways, faster as the swarm thins and the waves rise; in 1P, step down at the edges.
        if (formation.Count > 0)
        {
            var interval = Math.Max(2, (int)MathF.Round(Math.Max(4, 18 - Wave) * formation.Count / (float)Math.Max(1, formationSize)));
            if (++marchCounter >= interval)
            {
                marchCounter = 0;
                var minX = formation.Min(e => swarmX + e.SlotX);
                var maxX = formation.Max(e => swarmX + e.SlotX + 5);
                if ((swarmDirection > 0 && maxX >= 63) || (swarmDirection < 0 && minX <= 0))
                {
                    swarmDirection = -swarmDirection;
                    if (!TwoPlayer) swarmY += 2;
                }
                else swarmX += swarmDirection;
            }
        }
        PlaceFormation();

        // Divers peel off and swoop.
        var diveEvery = Math.Max(40, 80 - Wave * 4);
        if (step % diveEvery == 0 && formation.Count > 0)
        {
            var candidates = formation.Where(e => e.Kind == EnemyKind.Diver || Wave >= 4).ToList();
            if (candidates.Count > 0) StartDive(candidates[random.Next(candidates.Count)]);
        }

        // Fire: a random member, at a random living ship. Bombers drop bombs.
        var fireEvery = Math.Max(10, 30 - Wave * 2);
        if (step % fireEvery == 0 && formation.Count > 0)
        {
            var shooter = formation[random.Next(formation.Count)];
            var target = RandomTarget();
            if (target != null)
            {
                var direction = target.Y > shooter.Y ? 1 : -1;
                if (shooter.Kind == EnemyKind.Bomber)
                    shots.Add(new Shot { X = shooter.CentreX, Y = shooter.Y + (direction > 0 ? 4 : -1), Vy = 0.5f * direction, Owner = -1, Bomb = true });
                else EnemyFire(shooter.CentreX, shooter.Y + (direction > 0 ? 4 : -1), target);
            }
        }

        foreach (var e in enemies) MoveLoose(e);
    }

    private Ship? RandomTarget()
    {
        var alive = ships.Where(s => s.Alive).ToList();
        return alive.Count == 0 ? null : alive[random.Next(alive.Count)];
    }

    private void StartDive(Enemy e)
    {
        var target = RandomTarget();
        if (target == null) return;
        e.State = EnemyState.Diving;
        Sfx.PlayVaried(Sfx.Whoosh, 0.35f, 1.3f);
        e.DiveSteps = 0;
        e.DiveDirection = target.Y > e.Y ? 1 : -1;
        e.TargetX = target.X;
    }

    private void EnemyFire(float x, float y, Ship target)
    {
        var direction = target.CentreY > y ? 1 : -1;
        var speed = Math.Min(1.6f, 1.0f + Wave * 0.05f);
        var aim = Math.Clamp((target.CentreX - x) / Math.Max(8, Math.Abs(target.CentreY - y)) * speed, -0.25f, 0.25f);
        shots.Add(new Shot { X = x, Y = y, Vx = aim, Vy = speed * direction, Owner = -1 });
        Sfx.PlayVaried(Sfx.EnemyShot, 0.3f);
    }

    // Divers, returning divers and loose minis.
    private void MoveLoose(Enemy e)
    {
        switch (e.State)
        {
            case EnemyState.Diving:
                e.DiveSteps++;
                e.X = Math.Clamp(e.X + MathF.Sin(e.DiveSteps / 9f) * 1.3f + (e.TargetX - e.X) * 0.02f, 0, 59);
                e.Y += 1.1f * e.DiveDirection;
                if (e.DiveSteps % 2 == 0) trails.Add((int)e.CentreX, (int)e.CentreY, 1, 1, Sprites.Colors[e.Kind], 6);
                if (e.DiveSteps % 14 == 0 && RandomTarget() is { } t) EnemyFire(e.CentreX, e.Y + (e.DiveDirection > 0 ? 4 : -1), t);
                if (e.Y > 66 || e.Y < -6)
                {
                    // Off the screen: come back in from the other edge to its place in the swarm.
                    e.State = EnemyState.Returning;
                    e.Y = e.DiveDirection > 0 ? -6 : 66;
                    e.X = swarmX + e.SlotX;
                }
                break;
            case EnemyState.Returning:
                var tx = swarmX + e.SlotX;
                var ty = swarmY + e.SlotY;
                var dx = tx - e.X;
                var dy = ty - e.Y;
                var distance = MathF.Sqrt(dx * dx + dy * dy);
                if (distance < 1.6f) e.State = EnemyState.Formation;
                else
                {
                    e.X += dx / distance * 1.5f;
                    e.Y += dy / distance * 1.5f;
                }
                break;
            case EnemyState.Free:
                e.X += e.Vx;
                e.Y += e.Vy;
                if (e.X < 0 || e.X > 59) e.Vx = -e.Vx;
                if (e.Y > 66 || e.Y < -6) e.Dead = true;
                break;
        }
    }

    // ---------- The boss ----------

    private void UpdateBoss()
    {
        var b = boss!;
        if (bossDyingAt >= 0)
        {
            var since = step - bossDyingAt;
            if (since % 5 == 0 && since < 40)
            {
                var (x, y) = (b.Left + Rand(4, Boss.Width - 4), b.Top + Rand(2, b.Height - 2));
                Sfx.PlayVaried(Sfx.Explosion, 0.6f);
                blasts.Add(new Ring(x, y, 0.8f, 6) { Color = Color.White, AltColor = Color.FromArgb(255, 120, 40) });
                for (var i = 0; i < 14; i++)
                    particles.Add(x, y, Rand(-1.2f, 1.2f), Rand(-1.2f, 1.2f), i % 2 == 0 ? Color.FromArgb(255, 120, 40) : Gold, (int)Rand(10, 22));
            }
            if (since % 5 == 2) shake.Start(4);
            if (since == 40)
            {
                flash.Start(4, Color.FromArgb(80, 64, 0));
                for (var i = 0; i < 60; i++)
                    particles.Add(b.CoreX, b.CoreY, Rand(-1.5f, 1.5f), Rand(-1.5f, 1.5f), i % 3 == 0 ? Color.White : Gold, (int)Rand(16, 32));
                AddScore(ships[bossKiller], 2000 * Wave / 5, b.CoreX, b.CoreY, Gold);
                boss = null;
                bossDyingAt = -1;
                BossesBeaten++;
            }
            return;
        }

        b.Update();
        foreach (var e in enemies) MoveLoose(e);
        var targets = ships.Where(s => s.Alive).ToList();
        if (targets.Count == 0) return;

        var fanEvery = b.Phase == 1 ? 45 : b.Phase == 2 ? 70 : 60;
        if (step % fanEvery == 0)
        {
            foreach (var t in targets)
            {
                var direction = t.Y > b.CoreY ? 1 : -1;
                var y = direction > 0 ? b.Top + b.Height : b.Top - 1;
                for (var i = -2; i <= 2; i++)
                {
                    var angle = i * 0.25f;
                    shots.Add(new Shot { X = b.CoreX, Y = y, Vx = MathF.Sin(angle) * 1.0f, Vy = MathF.Cos(angle) * 1.0f * direction, Owner = -1 });
                }
            }
        }
        if (b.Phase >= 2 && step % 90 == 45)
        {
            var t = targets[random.Next(targets.Count)];
            var diver = NewEnemy(EnemyKind.Diver, 0, 0);
            diver.X = b.CoreX - 2;
            diver.Y = t.Y > b.CoreY ? b.Top + b.Height : b.Top - 4;
            diver.State = EnemyState.Diving;
            diver.DiveDirection = t.Y > b.CoreY ? 1 : -1;
            diver.TargetX = t.X;
            enemies.Add(diver);
        }
        enemies.RemoveAll(e => e.State == EnemyState.Returning); // Boss divers don't come back.

        // Phase 3: the beam. A blinking warning down a column for a second, then it fires.
        if (b.Phase == 3)
        {
            if (beamX < 0 && step % 120 == 0)
            {
                var t = targets[random.Next(targets.Count)];
                beamX = (int)t.CentreX;
                beamFacing = t.Y > b.CoreY ? 1 : -1;
                beamWarnUntil = step + 30;
                beamFireUntil = step + 48;
            }
            if (beamX >= 0 && step >= beamWarnUntil)
            {
                if (step == beamWarnUntil) shake.Start(18, 1, sidewaysOnly: true);
                var from = beamFacing > 0 ? b.Top + b.Height : 0;
                var to = beamFacing > 0 ? 64 : b.Top;
                bunkers.Erase(beamX - 1, from, 3, to - from);
                foreach (var s in ships)
                    if (s.Alive && Math.Abs(s.CentreX - beamX) < 3 && s.CentreY >= from && s.CentreY <= to) HitShip(s);
                if (step >= beamFireUntil) beamX = -1;
            }
        }
    }

    private void HitBoss(Shot shot)
    {
        var b = boss!;
        var result = b.Hit(shot.X, shot.Y);
        var owner = ships[shot.Owner];
        switch (result)
        {
            case Boss.HitResult.Armour:
                particles.Add(shot.X, shot.Y, Rand(-0.5f, 0.5f), -shot.Vy * 0.2f, Color.FromArgb(150, 80, 200), 5);
                Sfx.PlayVaried(Sfx.Clang, 0.4f);
                break;
            case Boss.HitResult.Segment:
            case Boss.HitResult.Core:
                particles.Add(shot.X, shot.Y, Rand(-0.6f, 0.6f), -shot.Vy * 0.3f, Color.White, 6);
                Sfx.PlayVaried(Sfx.Hit, 0.5f);
                if (result == Boss.HitResult.Core) AddScore(owner, 20, shot.X, shot.Y, Color.White, quiet: true);
                break;
            case Boss.HitResult.SegmentBroken:
                particles.Shatter((int)shot.X - 2, (int)shot.Y - 2, 5, 4, Color.FromArgb(120, 220, 140));
                Sfx.Play(Sfx.SmallExplosion);
                shake.Start(4);
                hitStop.Trigger(3);
                AddScore(owner, 200 * Math.Max(1, Wave / 5), shot.X, shot.Y, Color.White);
                break;
            case Boss.HitResult.Killed:
                StartBossDeath(owner.Id);
                break;
        }
    }

    private void StartBossDeath(int killer)
    {
        bossDyingAt = step;
        bossKiller = killer;
        hitStop.Trigger(10);
        flash.Start(3, Color.White);
        beamX = -1;
        foreach (var e in enemies) { e.Dead = true; Shatter(e); }
        foreach (var s in shots) if (s.Owner < 0) s.Dead = true;
    }

    // ---------- Courier and capsules ----------

    private void UpdateCourier()
    {
        if (courier == null && step % 420 == 210 && boss == null)
        {
            var fromLeft = step / 420 % 2 == 0;
            var y = TwoPlayer ? (step / 840 % 2 == 0 ? 18 : 41) : 5;
            courier = new Courier { X = fromLeft ? -6 : 66, Y = y, Vx = fromLeft ? 0.6f : -0.6f, Points = 100 * (1 + random.Next(3)) };
        }
        if (courier != null)
        {
            courier.X += courier.Vx;
            if (courier.X > 68 || courier.X < -8) courier = null;
        }
    }

    private void UpdateCapsules()
    {
        foreach (var c in capsules)
        {
            var s = ships[c.Owner];
            c.Y += s.CentreY > c.Y ? 0.5f : -0.5f;
            c.X += (s.CentreX - c.X) * 0.03f;
            if (s.Alive && Math.Abs(c.X - s.CentreX) < 3 && Math.Abs(c.Y - s.CentreY) < 3)
            {
                c.Dead = true;
                Collect(s, c.Kind);
            }
            else if (c.Y > 64 || c.Y < 0 || (s.Facing < 0 ? c.Y > s.Y + 3 : c.Y < s.Y - 1)) c.Dead = true;
        }
    }

    private void Collect(Ship ship, PowerKind kind)
    {
        string name;
        switch (kind)
        {
            case PowerKind.Spread: ship.Spread = 300; name = "SPREAD"; break;
            case PowerKind.Pierce: ship.Pierce = 300; name = "PIERCE"; break;
            case PowerKind.Twin: ship.Twin = 450; name = "TWIN"; break;
            case PowerKind.Patch: bunkers.Rebuild(TwoPlayer ? ship.Id : -1); name = "PATCH"; break;
            default:
                if (mode == SwarmfallMode.Coop) teamLives = Math.Min(9, teamLives + 1);
                else ship.Lives = Math.Min(5, ship.Lives + 1);
                name = "1UP";
                break;
        }
        Pop(ship.Id, name, ship.CentreX, ship.CentreY + 6 * ship.Facing, Gold);
        Sfx.Play(kind == PowerKind.Life ? Sfx.ExtraLife : kind == PowerKind.Patch ? Sfx.Pickup : Sfx.PowerUp);
        for (var i = 0; i < 12; i++)
            particles.Add(ship.CentreX, ship.CentreY, Rand(-1, 1), Rand(-1, 1), i % 2 == 0 ? Gold : Color.White, 12);
    }

    private static readonly Dictionary<PowerKind, Color> CapsuleColors = new()
    {
        [PowerKind.Spread] = Color.FromArgb(255, 196, 0),
        [PowerKind.Pierce] = Color.FromArgb(200, 240, 255),
        [PowerKind.Twin] = Color.FromArgb(47, 224, 106),
        [PowerKind.Patch] = Color.FromArgb(120, 190, 90),
        [PowerKind.Life] = Color.FromArgb(255, 79, 166),
    };

    // ---------- Shots ----------

    private void UpdateShots()
    {
        var bursts = new List<Shot>();
        foreach (var s in shots)
        {
            s.X += s.Vx;
            s.Y += s.Vy;
            s.Age++;
            if (s.Bomb && s.Age > 40)
            {
                s.Dead = true;
                for (var a = 0; a < 8; a++)
                {
                    var angle = a * MathF.PI / 4;
                    bursts.Add(new Shot { X = s.X, Y = s.Y, Vx = MathF.Cos(angle) * 0.8f, Vy = MathF.Sin(angle) * 0.8f, Owner = -1 });
                }
                for (var i = 0; i < 6; i++) particles.Add(s.X, s.Y, Rand(-0.6f, 0.6f), Rand(-0.6f, 0.6f), BombColor, 8);
            }
        }
        shots.AddRange(bursts);

        foreach (var s in shots)
        {
            if (s.Dead) continue;
            if (s.Owner >= 0) PlayerShot(s);
            else SwarmShot(s);
        }
    }

    private void PlayerShot(Shot s)
    {
        foreach (var e in enemies)
        {
            if (e.Dead || !e.Contains(s.X, s.Y)) continue;
            if (!s.Pierce) s.Dead = true;
            if (--e.Hp <= 0) Kill(e, s.Owner);
            else
            {
                Sfx.PlayVaried(Sfx.Clang, 0.4f);
                e.Flash = 4;
                for (var i = 0; i < 4; i++) particles.Add(s.X, s.Y, Rand(-0.6f, 0.6f), -s.Vy * 0.3f, Color.White, 6);
            }
            if (s.Dead) return;
        }
        if (courier != null && Math.Abs(s.X - (courier.X + 2.5f)) < 3.5f && Math.Abs(s.Y - (courier.Y + 1.5f)) < 3)
        {
            s.Dead = true;
            var c = courier;
            courier = null;
            particles.Shatter((int)c.X, (int)c.Y, 5, 3, Color.White);
            Sfx.Play(Sfx.Bonus, 0.8f);
            var kind = random.NextDouble() < 0.1 ? PowerKind.Life : (PowerKind)random.Next(4);
            capsules.Add(new Capsule { X = c.X + 2, Y = c.Y + 2, Owner = s.Owner, Kind = kind });
            AddScore(ships[s.Owner], c.Points, c.X + 2, c.Y, Gold);
            return;
        }
        if (boss != null && bossDyingAt < 0 && boss.Covers(s.X, s.Y))
        {
            s.Dead = true;
            HitBoss(s);
            return;
        }
        if (bunkers.Hit(s.X, s.Y)) s.Dead = true;
    }

    private void SwarmShot(Shot s)
    {
        if (bunkers.Hit(s.X, s.Y))
        {
            s.Dead = true;
            particles.Add(s.X, s.Y, Rand(-0.4f, 0.4f), Rand(-0.4f, 0.4f), Color.FromArgb(106, 143, 78), 10);
            Sfx.PlayVaried(Sfx.Break, 0.4f);
            return;
        }
        foreach (var ship in ships)
        {
            if (!ship.Alive) continue;
            var hitbox = ship.ShieldSteps > 0 ? (5f, 4f) : (2.6f, 2f);
            if (Math.Abs(s.X - ship.CentreX) >= hitbox.Item1 || Math.Abs(s.Y - ship.CentreY) >= hitbox.Item2) continue;
            s.Dead = true;
            if (ship.ShieldSteps > 0) { particles.Add(s.X, s.Y, 0, 0, Shield, 6); Sfx.Play(Sfx.Clang, 0.6f); }
            else HitShip(ship);
            return;
        }
    }

    private void CheckEnemyContact()
    {
        foreach (var e in enemies)
        {
            if (e.Dead || e.State == EnemyState.Returning) continue;
            bunkers.Erase((int)MathF.Round(e.X), (int)MathF.Round(e.Y), 5, 4);
            foreach (var ship in ships)
            {
                if (!ship.Alive) continue;
                if (Math.Abs(e.CentreX - ship.CentreX) >= 4 || Math.Abs(e.CentreY - ship.CentreY) >= 3) continue;
                e.Dead = true;
                Shatter(e);
                if (ship.ShieldSteps == 0) HitShip(ship);
            }
        }
    }

    // The swarm reaching a player's line: in 1P it's over; in versus that player loses a life.
    private void CheckInvasion()
    {
        var formation = enemies.Where(e => e.State == EnemyState.Formation).ToList();
        if (formation.Count == 0) return;
        if (!TwoPlayer)
        {
            var ship = ships[0];
            if (formation.Max(e => e.Y + 4) >= ship.Y - 1 && !ship.Out)
            {
                ship.Lives = 1;
                HitShip(ship, force: true);
            }
            return;
        }
        if (mode != SwarmfallMode.Versus) return;
        var low = formation.Max(e => e.Y + 4);
        var high = formation.Min(e => e.Y);
        Ship? victim = low >= 46 ? ships[0] : high <= 17 ? ships[1] : null;
        if (victim == null) return;
        tug = 0;
        swarmY = swarmBaseY;
        PlaceFormation();
        if (victim.Alive) HitShip(victim, force: true);
        else victim.Lives = Math.Max(0, victim.Lives - 1);
        ShowBanner("BREACH!", 30);
    }

    // ---------- Nova ----------

    private void UpdateRing()
    {
        if (ring == null) return;
        ring.Update();
        if (!ring.Active)
        {
            ring = null;
            return;
        }
        foreach (var s in shots) if (s.Owner < 0 && ring.Contains(s.X, s.Y)) s.Dead = true;
        foreach (var e in enemies)
        {
            if (e.Dead || !ring.Contains(e.CentreX, e.CentreY)) continue;
            Kill(e, ringOwner);
            if (novaBolts.Count < NovaBoltsMax)
                novaBolts.Add(new Lightning(ring.X, ring.Y, e.CentreX, e.CentreY) { Forks = 1, Life = 9 });
        }
        if (courier != null && ring.Contains(courier.X + 2, courier.Y + 1)) courier = null;
        if (boss != null && bossDyingAt < 0)
        {
            foreach (var seg in boss.Segments)
            {
                if (seg.Hp <= 0 || ringHitSegments.Contains(seg)) continue;
                var r = boss.RectOf(seg);
                if (!ring.Contains(r.X + 2.5f, r.Y + 2)) continue;
                ringHitSegments.Add(seg);
                var result = boss.Hit(r.X + 2, r.Y + 1, 2);
                if (result == Boss.HitResult.SegmentBroken) particles.Shatter(r.X, r.Y, 5, 4, Color.FromArgb(120, 220, 140));
            }
            if (!ringHitCore && ring.Contains(boss.CoreX, boss.CoreY))
            {
                ringHitCore = true;
                var core = boss.CoreRect;
                if (boss.Hit(core.X + 1, core.Y + 1, 4) == Boss.HitResult.Killed) StartBossDeath(ringOwner);
            }
        }
        if (mode == SwarmfallMode.Versus) tug += ringOwner == 0 ? -0.3f : 0.3f;
    }

    // ---------- Kills, hits, scores ----------

    private void Kill(Enemy e, int owner)
    {
        if (e.Dead) return;
        e.Dead = true;
        Kills++;
        var ship = ships[owner];
        var before = ship.Combo;
        ship.Combo = ship.ComboSteps > 0 ? Math.Min(5, ship.Combo + 1) : 1;
        ship.ComboSteps = 24;
        ship.Nova = Math.Min(Ship.NovaCharge, ship.Nova + 1);
        var points = Enemy.PointsOf(e.Kind) * ship.Combo;
        var text = ship.Combo > before && ship.Combo >= 3 ? "X" + ship.Combo : "+" + points;
        AddScore(ship, points, e.CentreX, e.Y, ship.Combo >= 3 ? Gold : Color.White, label: text);
        Shatter(e);
        Sfx.PlayVaried(e.State == EnemyState.Diving ? Sfx.SmallExplosion : Sfx.Pop, 0.7f, 1 + ship.Combo * 0.05f);
        if (ship.Combo >= 3 && ship.Combo > before) Sfx.Play(Sfx.Combo, 0.7f, 0.8f + ship.Combo * 0.1f);
        if (e.State == EnemyState.Diving) shake.Start(4);

        if (e.Kind == EnemyKind.Splitter)
        {
            // Two fast minis fly at the one who split it.
            foreach (var vx in new[] { -0.9f, 0.9f })
                spawned.Add(new Enemy { Kind = EnemyKind.Mini, Hp = 1, X = e.X, Y = e.Y, Vx = vx, Vy = -ship.Facing * 0.6f, State = EnemyState.Free });
        }
        if (mode == SwarmfallMode.Versus) tug += owner == 0 ? -1 : 1;
        if (mode == SwarmfallMode.Coop)
        {
            var partner = ships[1 - owner];
            if (partner.Out && ++partner.ReviveKills >= 10) Revive(partner);
        }
    }

    private void Revive(Ship ship)
    {
        ship.Out = false;
        ship.ReviveKills = 0;
        ship.DeadSteps = 1;
        Sfx.Play(Sfx.PowerUp);
        Pop(ship.Id, "REVIVED", 32, ship.CentreY + 6 * ship.Facing, Gold);
    }

    private void Shatter(Enemy e) =>
        particles.Shatter((int)e.X, (int)e.Y, 5, 4, e.Kind == EnemyKind.Shellback ? Color.FromArgb(156, 201, 255) : Sprites.Colors[e.Kind]);

    private void AddScore(Ship ship, int points, float x, float y, Color color, string? label = null, bool quiet = false)
    {
        if (mode == SwarmfallMode.Coop) teamScore += points;
        else ship.Score += points;
        if (!quiet) Pop(ship.Id, label ?? "+" + points, x, y - 3, color);
    }

    /// <summary>A pop-up facing <paramref name="player"/>, at a point given in screen coordinates.</summary>
    private void Pop(int player, string text, float x, float y, Color color)
    {
        if (player == 0 || !TwoPlayer) pops[0].Add(text, x, Math.Clamp(y, 6, 56), color, 24);
        else pops[1].Add(text, 63 - x, Math.Clamp(63 - y, 6, 56), color, 24);
    }

    private void HitShip(Ship ship, bool force = false)
    {
        if (!ship.Alive || (!force && (ship.Invulnerable > 0 || ship.ShieldSteps > 0))) return;
        ship.HitThisWave = true;
        Sfx.Play(Sfx.Die);
        ship.Combo = 0;
        ship.ComboSteps = 0;
        ship.Spread = ship.Pierce = ship.Twin = 0;
        hitStop.Trigger(4);
        flash.Start(3, Color.FromArgb(60, 60, 70));
        shake.Start(8, 1, sidewaysOnly: true);
        for (var i = 0; i < 24; i++)
            particles.Add(ship.CentreX, ship.CentreY, Rand(-1.4f, 1.4f), Rand(-1.4f, 1.4f), i % 3 == 0 ? Color.White : PlayerColors[ship.Id], (int)Rand(14, 30));

        if (mode == SwarmfallMode.Coop)
        {
            if (teamLives > 0)
            {
                teamLives--;
                ship.DeadSteps = 40;
            }
            else
            {
                ship.Out = true;
                ship.ReviveKills = 0;
                Pop(ship.Id, "DOWN", 32, ship.CentreY + 6 * ship.Facing, Red);
            }
            return;
        }
        ship.Lives--;
        if (ship.Lives <= 0) ship.Out = true;
        else ship.DeadSteps = 40;
    }

    private void WaveCleared()
    {
        Sfx.Play(Sfx.Clear);
        foreach (var ship in TwoPlayer && mode == SwarmfallMode.Coop ? new[] { ships[0] } : ships)
        {
            if (mode == SwarmfallMode.Versus) break;
            var bonus = 500 * Wave;
            if (ships.All(s => !s.HitThisWave)) bonus += 1000;
            bonus += 50 * bunkers.Intact(-1);
            AddScore(ship, bonus, 32, 30, Gold, label: "CLEAR +" + bonus);
            if (mode == SwarmfallMode.Coop) Pop(1, "CLEAR +" + bonus, 32, 30, Gold);
        }
        StartWave(Wave + 1);
    }

    private void CheckEnd()
    {
        if (mode == SwarmfallMode.Versus)
        {
            if (!ships.Any(s => s.Out)) return;
            roundWinner = ships[0].Out && ships[1].Out ? -1 : ships[0].Out ? 1 : 0;
            if (roundWinner >= 0) wins[roundWinner]++;
            if (wins.Max() >= 2) overAt = step;
            else roundOverAt = step;
            return;
        }
        if (ships.All(s => s.Out)) overAt = step;
    }

    private void NextRound()
    {
        roundOverAt = -1;
        Round++;
        tug = 0;
        foreach (var s in ships)
        {
            s.Lives = 3;
            s.Out = false;
            s.DeadSteps = 0;
            s.Invulnerable = 60;
            s.Spread = s.Pierce = s.Twin = 0;
        }
        shots.Clear();
        capsules.Clear();
        bunkers.Rebuild(-1);
        StartWave(Wave);
        ShowBanner(wins[0] == 1 && wins[1] == 1 ? "DECIDER" : "ROUND " + Round);
    }

    private bool InDanger(Ship ship)
    {
        if (!ship.Alive) return false;
        var formation = enemies.Where(e => e.State == EnemyState.Formation).ToList();
        if (formation.Count == 0) return beamX >= 0 && Math.Abs(ship.CentreX - beamX) < 4;
        if (!TwoPlayer) return formation.Max(e => e.Y + 4) > ship.Y - 14;
        if (mode != SwarmfallMode.Versus) return false;
        return ship.Id == 0 ? formation.Max(e => e.Y + 4) > 40 : formation.Min(e => e.Y) < 23;
    }

    private void ShowBanner(string text, int steps = 40)
    {
        bannerText = text;
        banner.Show(text, steps);
    }

    private float Rand(float min, float max) => min + (float)random.NextDouble() * (max - min);

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);
        stars.Draw(d);
        DrawDanger(d);
        bunkers.Draw(d);
        trails.Draw(d);
        DrawEnemies(d);
        if (boss != null) DrawBoss(d);
        DrawCourier(d);
        DrawCapsules(d);
        DrawShots(d);
        foreach (var ship in ships) DrawShip(d, ship);
        ring?.Draw(d);
        novaBurst?.Draw(d);
        foreach (var b in novaBolts) b.Draw(d);
        particles.Draw(d);
        foreach (var b in blasts) b.Draw(d);

        var rotated = new RotatedDisplay(display);
        pops[0].Draw(display);
        if (TwoPlayer) pops[1].Draw(rotated);
        if (TwoPlayer)
        {
            DrawStrip(display, ships[0]);
            DrawStrip(rotated, ships[1]);
        }
        else DrawTopHud(display);

        if (banner.Active)
        {
            var color = step % 10 < 6 ? Color.White : Gold;
            Message(display, TwoPlayer ? 44 : 30, bannerText, color);
            if (TwoPlayer) Message(rotated, 44, bannerText, color);
        }
        DrawMessages(display, rotated);
    }

    private void DrawDanger(IDisplay d)
    {
        foreach (var ship in ships)
        {
            if (!InDanger(ship) || step % 12 >= 6) continue;
            var dark = Color.FromArgb(90, 16, 16);
            var (from, to) = !TwoPlayer ? (0, 64) : ship.Id == 0 ? (32, 64) : (0, 32);
            for (var y = from; y < to; y++)
            {
                d.SetPixel(0, y, dark);
                d.SetPixel(63, y, dark);
            }
        }
    }

    private void DrawEnemies(IDisplay d)
    {
        var frame = step / 8 % 2;
        foreach (var e in enemies)
        {
            var color = e.Flash > 0 && e.Flash % 2 == 0 ? Color.White
                : e.Kind == EnemyKind.Shellback && e.Hp == 1 ? Color.FromArgb(156, 201, 255)
                : Sprites.Colors[e.Kind];
            Sprites.Draw(d, Sprites.FrameOf(e.Kind, frame), (int)MathF.Round(e.X), (int)MathF.Round(e.Y), color,
                upsideDown: e.State == EnemyState.Diving && e.DiveDirection < 0);
        }
    }

    private void DrawBoss(IDisplay d)
    {
        var b = boss!;
        if (bossDyingAt < 0 || (step - bossDyingAt) % 4 < 2) b.Draw(d);
        if (beamX < 0) return;
        var from = beamFacing > 0 ? b.Top + b.Height : 0;
        var to = beamFacing > 0 ? 64 : b.Top;
        if (step < beamWarnUntil)
        {
            if (step % 6 < 3)
                for (var y = from; y < to; y += 2) d.SetPixel(beamX, y, Color.FromArgb(120, 30, 30));
        }
        else
        {
            d.DrawRectangle(beamX - 1, from, 3, to - from, Color.FromArgb(255, 90, 40), Color.FromArgb(255, 90, 40));
            d.DrawRectangle(beamX, from, 1, to - from, Color.White, Color.White);
        }
    }

    private void DrawCourier(IDisplay d)
    {
        if (courier == null) return;
        var color = step % 6 < 3 ? Color.White : Gold;
        Sprites.Draw(d, Sprites.Courier[step / 6 % 2], (int)courier.X, (int)courier.Y, color);
    }

    private void DrawCapsules(IDisplay d)
    {
        foreach (var c in capsules)
        {
            var color = CapsuleColors[c.Kind];
            var x = (int)c.X;
            var y = (int)c.Y;
            d.DrawRectangle(x, y, 2, 2, color, color);
            d.SetPixel(x + (step / 3 % 2), y + (step / 6 % 2), Color.White);
        }
    }

    private void DrawShots(IDisplay d)
    {
        foreach (var s in shots)
        {
            var x = (int)MathF.Round(s.X);
            var y = (int)MathF.Round(s.Y);
            var back = Math.Sign(s.Vy);
            if (s.Owner >= 0)
            {
                var color = s.Pierce ? Color.FromArgb(200, 240, 255) : PlayerColors[s.Owner];
                d.SetPixel(x, y, Color.White);
                d.SetPixel(x, y - back, color);
                if (s.Pierce) d.SetPixel(x, y - 2 * back, ColorFx.Dim(color, 0.5f));
            }
            else if (s.Bomb)
            {
                var color = step % 6 < 3 ? Color.White : BombColor;
                d.DrawRectangle(x, y, 2, 2, BombColor, BombColor);
                d.SetPixel(x + 1, y + 1, color);
            }
            else
            {
                d.SetPixel(x, y, EnemyShot);
                d.SetPixel(x, y - back, ColorFx.Dim(EnemyShot, 0.4f));
            }
        }
    }

    private void DrawShip(IDisplay d, Ship ship)
    {
        if (!ship.Alive) return;
        if (ship.Invulnerable > 0 && step % 4 < 2) return;
        var color = PlayerColors[ship.Id];
        var x = (int)MathF.Round(ship.X);
        var upsideDown = ship.Facing > 0;
        Sprites.Draw(d, Sprites.Ship, x, ship.Y, color, upsideDown: upsideDown);
        d.SetPixel(x + 2, upsideDown ? ship.Y + 2 : ship.Y, Color.White);
        if (ship.HasTwin && (ship.Twin > 60 || step % 6 < 3))
            Sprites.Draw(d, Sprites.Pod, (int)MathF.Round(ship.PodX), ship.Y + 1, ColorFx.Dim(color, 0.8f), 3, upsideDown);
        if (ship.ShieldSteps > 0 && (ship.ShieldSteps > 10 || step % 4 < 2))
        {
            for (var a = 0; a < 24; a++)
            {
                var angle = a * MathF.Tau / 24;
                d.SetPixel((int)MathF.Round(ship.CentreX + MathF.Cos(angle) * 4.5f), (int)MathF.Round(ship.CentreY + MathF.Sin(angle) * 3.5f), Shield);
            }
        }
    }

    // One player: score and combo top left, nova charge in the middle, lives top right.
    private void DrawTopHud(IDisplay d)
    {
        var ship = ships[0];
        var score = ship.Score.ToString();
        TinyFont.Draw(d, 0, 0, ship.Combo > 2 ? Gold : Color.White, score);
        if (ship.Combo > 1) TinyFont.Draw(d, TinyFont.Width(score) + 2, 0, Gold, "X" + ship.Combo);
        DrawNovaBar(d, ship, 26, 0);
        DrawPowers(d, ship, 26, 2);
        for (var i = 0; i < Math.Min(ship.Lives, 5); i++) DrawLife(d, 61 - i * 4, 1, PlayerColors[0]);
    }

    // Two players: each strip faces its player, at the bottom of their own view.
    private void DrawStrip(IDisplay d, Ship ship)
    {
        var color = PlayerColors[ship.Id];
        var score = (mode == SwarmfallMode.Coop ? teamScore : ship.Score).ToString();
        TinyFont.Draw(d, 1, 58, ship.Combo > 2 ? Gold : color, score);
        DrawNovaBar(d, ship, 26, 63);
        DrawPowers(d, ship, 26, 61);
        var lives = mode == SwarmfallMode.Coop ? teamLives : ship.Lives;
        for (var i = 0; i < Math.Min(lives, 5); i++) DrawLife(d, 61 - i * 4, 59, color);
        if (mode == SwarmfallMode.Versus)
            for (var i = 0; i < 2; i++)
            {
                var pip = i < wins[ship.Id] ? Gold : Empty;
                d.DrawRectangle(40 + i * 3, 59, 2, 2, pip, pip);
            }
        if (ship.Out && mode == SwarmfallMode.Coop)
            TinyFont.Draw(d, 20, 52, Red, "DOWN " + (10 - ship.ReviveKills));
    }

    private void DrawNovaBar(IDisplay d, Ship ship, int x, int y)
    {
        var charged = ship.Nova >= Ship.NovaCharge;
        for (var i = 0; i < Ship.NovaCharge; i++)
        {
            var color = i < ship.Nova ? (charged && step % 8 < 4 ? Color.White : NovaBlue) : Empty;
            d.SetPixel(x + i, y, color);
        }
    }

    // A pixel of each active power-up's colour, blinking as it runs out.
    private void DrawPowers(IDisplay d, Ship ship, int x, int y)
    {
        var i = 0;
        foreach (var (steps, kind) in new[] { (ship.Spread, PowerKind.Spread), (ship.Pierce, PowerKind.Pierce), (ship.Twin, PowerKind.Twin) })
        {
            if (steps <= 0) continue;
            if (steps > 60 || step % 6 < 3) d.DrawRectangle(x + i * 4, y, 3, 1, CapsuleColors[kind], CapsuleColors[kind]);
            i++;
        }
    }

    private static void DrawLife(IDisplay d, int x, int y, Color color)
    {
        d.SetPixel(x + 1, y, color);
        d.DrawRectangle(x, y + 1, 3, 1, color, color);
    }

    private void DrawMessages(IDisplay display, IDisplay rotated)
    {
        var showRound = roundOverAt >= 0 && step - roundOverAt > 20;
        var showEnd = overAt >= 0 && step - overAt > 20;
        if (!showRound && !showEnd) return;
        var blink = step % 20 < 14;
        if (mode == SwarmfallMode.Versus)
        {
            foreach (var ship in ships)
            {
                var view = ship.Id == 0 ? display : rotated;
                var won = roundWinner == ship.Id;
                var text = roundWinner < 0 ? "DRAW" : won ? (showEnd ? "CHAMPION" : "ROUND WON") : "ROUND LOST";
                var color = roundWinner < 0 ? Color.White : won ? Gold : Red;
                Message(view, 36, text, blink ? color : ColorFx.Dim(color, 0.6f));
            }
            return;
        }
        Message(display, TwoPlayer ? 36 : 26, "GAME OVER", blink ? Color.White : ColorFx.Dim(Color.White, 0.6f));
        if (TwoPlayer) Message(rotated, 36, "GAME OVER", blink ? Color.White : ColorFx.Dim(Color.White, 0.6f));
        if (!TwoPlayer) Message(display, 33, ships[0].Score.ToString(), Gold);
    }

    private static void Message(IDisplay d, int y, string text, Color color)
    {
        d.DrawRectangle(0, y - 2, 64, 9, Color.Black, Color.Black);
        TinyFont.DrawCentered(d, 32, y, color, text);
    }
}
