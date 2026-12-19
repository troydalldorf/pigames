using System.Diagnostics;
using System.Drawing;
using Blitz.Bits;
using Core;
using Core.Effects;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace Blitz;

/// <summary>
/// Blitz: your plane loses height with every pass over the city. Flatten every building before
/// you fly into one, then bring the plane in to land on the empty field and the pilot climbs out
/// to celebrate. Hit a building and the pilot bails out on a parachute; you have three planes.
///
/// Controls: Green drops a bomb; Blue drops a mega bomb that flattens a whole building (you start
/// with one, earn more from blimps and hit streaks); stick left throttles back, right opens up.
///
/// Buildings: red brick (a bomb takes two floors), steel offices (one floor), glass towers (four
/// floors) and orange fuel tanks, which blow up the buildings either side.
///
/// Runs in fixed 30-per-second steps timed by a clock, like the other rebuilt games.
/// </summary>
public partial class BlitzGame : IPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int StepsPerSecond = 30;
    private const double StepMs = 1000.0 / StepsPerSecond;
    public const int CruiseY = 7;
    public const int GroundPlaneY = City.GroundY - Art.PlaneHeight - 1;   // Wheels on the grass.
    private const int TouchdownX = 18;
    private const int MaxMegas = 3;

    public enum Phase { Intro, Flying, Crashed, Landing, Celebrate, Takeoff, Over }
    private enum LandingStage { WaitWrap, Glide, Roll, Stopped }
    public enum PilotMode { Hidden, Ejecting, Chute, Standing, Walking, ClimbOut, Hop, Cheer, Boarding }

    public class Bomb
    {
        public float X, Y, Vy;
        public bool Mega;
    }

    public class Blimp
    {
        public float X, Y;
    }

    private readonly Func<double> clockMs;
    private readonly Random random;

    // The plane.
    private float planeX, planeY, speed;
    private bool gearDown;
    private float propSpin;
    private bool brake, boost;

    // The pilot, when out of the plane.
    private float pilotX, pilotY, pilotVx, pilotVy;
    private int pilotTimer, pilotJumps, pilotFacing = 1;

    private readonly List<Bomb> bombs = new();
    private readonly List<(int Column, int Power, int At)> chain = new();
    private Blimp? blimp;
    private int nextBlimpAt;
    private readonly int[] burnUntil = new int[City.Columns];
    private readonly bool[] rubble = new bool[City.Columns];

    private LandingStage landing;
    private float glideStartY;
    private int phaseStep, riseStart;
    private int streak, missesThisLevel;
    private bool greenWas, blueWas;
    private int greenPressedAt = -100, bluePressedAt = -100;
    private (bool Green, bool Blue) lightsShown;
    private int lightsWrittenAt = -100;

    private double lastMs = double.NaN;
    private readonly MusicLoop music = new();
    private double accumulatedMs;

    /// <param name="startLevel">Tests start later levels.</param>
    public BlitzGame(Func<double>? clockMs = null, Random? random = null, int startLevel = 1)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        Level = startLevel - 1;
        City = null!;
        NextLevel();
    }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "blitz";
    public string HighScoreTitle => "BLITZ";
    public int FinalScore => Score;

    // Read-only views, for drawing, tests and tools.
    public City City { get; private set; }
    public int Level { get; private set; }
    public int Score { get; private set; }
    public int Lives { get; private set; } = 3;
    public int Megas { get; private set; } = 1;
    public int Steps { get; private set; }
    public Phase CurrentPhase { get; private set; }
    public PilotMode Pilot { get; private set; } = PilotMode.Hidden;
    public float PlaneX => planeX;
    public float PlaneY => planeY;
    public float PilotX => pilotX;
    public float PilotY => pilotY;
    public IReadOnlyList<Bomb> Bombs => bombs;
    public Blimp? CurrentBlimp => blimp;
    public int Landings { get; private set; }
    public int Crashes { get; private set; }
    public int BlimpsHit { get; private set; }
    public int ChainBlasts { get; private set; }
    public int MaxBombs => Level >= 4 ? 2 : 1;
    public int Multiplier => 1 + Math.Min(streak / 3, 4);
    public bool Night => Level % 3 == 0;
    public float PlaneSpeed => Math.Min(0.9f + 0.1f * (Level - 1), 2.1f);
    /// <summary>How far the plane drops each pass: faster from level 5, faster again from 9.</summary>
    public int Descent => Level <= 4 ? 2 : Level <= 8 ? 3 : 4;
    private bool CanBomb => CurrentPhase == Phase.Flying;

    private void NextLevel()
    {
        Level++;
        City = new City(Level, random);
        Array.Clear(burnUntil);
        Array.Clear(rubble);
        bombs.Clear();
        chain.Clear();
        blimp = null;
        nextBlimpAt = Steps + 300;
        missesThisLevel = 0;
        gearDown = false;
        planeX = -Art.PlaneWidth;
        planeY = CruiseY;
        speed = PlaneSpeed;
        Pilot = PilotMode.Hidden;
        SetPhase(Phase.Intro);
        riseStart = Steps + 22;
        bannerText = $"LEVEL {Level}";
        banner.Show(bannerText, 44);
    }

    private void SetPhase(Phase phase)
    {
        CurrentPhase = phase;
        phaseStep = Steps;
    }

    private int InPhase => Steps - phaseStep;

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        brake = stick.IsLeft();
        boost = stick.IsRight();
        var green = buttons.IsGreenPushed();
        var blue = buttons.IsBluePushed();
        if (green && !greenWas) greenPressedAt = Steps;
        if (blue && !blueWas) bluePressedAt = Steps;
        greenWas = green;
        blueWas = blue;

        // Green: a bomb is ready (or, while celebrating, press to carry on). Blue: a mega bomb is ready.
        // Written only when they change (each write is a slow I2C transfer), or every half second.
        var lights = (Green: CanBomb && bombs.Count(b => !b.Mega) < MaxBombs || CurrentPhase == Phase.Celebrate && Steps % 20 < 10,
                      Blue: CanBomb && Megas > 0 && !bombs.Any(b => b.Mega));
        if (lights == lightsShown && Steps - lightsWrittenAt < StepsPerSecond / 2) return;
        console.LightButtons(red: false, green: lights.Green, blue: lights.Blue, yellow: false);
        lightsShown = lights;
        lightsWrittenAt = Steps;
    }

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

    /// <summary>Faster in later cities and once the plane is low; soft while the pilot parachutes down, silent at the end.</summary>
    private void PlayMusic()
    {
        if (CurrentPhase == Phase.Over) return;
        var low = CurrentPhase == Phase.Flying && planeY >= GroundPlaneY * 0.6f;
        music.Play(BlitzMusic.March, BlitzMusic.Pace(Level, low), CurrentPhase == Phase.Crashed ? 0.35f : 0.6f);
    }

    private void Step()
    {
        Steps++;
        UpdateEffects();
        if (hitStop.Consume()) return;

        UpdateBombs();
        UpdateChain();
        UpdatePilot();
        UpdateBurning();
        if (blimp != null && CurrentPhase != Phase.Flying) DriftBlimp();

        switch (CurrentPhase)
        {
            case Phase.Intro:
                if (InPhase >= 56) { SetPhase(Phase.Flying); speed = PlaneSpeed; }
                break;
            case Phase.Flying:
                Fly();
                break;
            case Phase.Crashed:
                Crashed();
                break;
            case Phase.Landing:
                Land();
                break;
            case Phase.Celebrate:
                Celebrate();
                break;
            case Phase.Takeoff:
                Takeoff();
                break;
            case Phase.Over:
                if (InPhase >= 150) State = GameOverState.EndOfGame;
                break;
        }
    }

    // ---- Flying and bombing ----------------------------------------------------------------

    private void Fly()
    {
        var throttle = brake ? 0.55f : boost ? 1.45f : 1f;
        planeX += PlaneSpeed * throttle;
        propSpin += 1;
        if (planeX >= 64)
        {
            planeX = -Art.PlaneWidth;
            planeY = Math.Min(planeY + Descent, GroundPlaneY);
        }

        if (Steps - greenPressedAt <= 6 && bombs.Count(b => !b.Mega) < MaxBombs && planeX >= -4 && planeX <= 57)
        {
            greenPressedAt = -100;
            bombs.Add(new Bomb { X = planeX + 6, Y = planeY + 4, Vy = 0.8f });
            Sfx.PlayVaried(BlitzSounds.BombDrop);
        }
        if (Steps - bluePressedAt <= 6 && Megas > 0 && !bombs.Any(b => b.Mega) && planeX >= -4 && planeX <= 57)
        {
            bluePressedAt = -100;
            Megas--;
            bombs.Add(new Bomb { X = planeX + 6, Y = planeY + 4, Vy = 1.0f, Mega = true });
            Sfx.Play(BlitzSounds.MegaDrop);
        }

        UpdateBlimp();

        var hit = PlaneHitsColumn();
        if (hit >= 0)
        {
            Crash(hit);
            return;
        }

        if (City.Cleared && chain.Count == 0) StartLanding();
    }

    /// <summary>The column the plane's body has flown into, or -1.</summary>
    private int PlaneHitsColumn()
    {
        var bottom = planeY + Art.PlaneHeight - 1;
        for (var c = 0; c < City.Columns; c++)
        {
            if (City.Floors(c) == 0) continue;
            var left = c * City.ColumnWidth;
            var right = left + City.BuildingWidth - 1;
            if (planeX + 11 < left || planeX + 1 > right) continue;
            if (bottom >= City.TopY(c)) return c;
        }
        return -1;
    }

    /// <summary>True for a building the plane will fly into on this pass or the next.</summary>
    public bool InDanger(int column) =>
        CurrentPhase == Phase.Flying && City.Floors(column) > 0 && City.TopY(column) <= planeY + Art.PlaneHeight - 1 + Descent;

    private void UpdateBombs()
    {
        for (var i = bombs.Count - 1; i >= 0; i--)
        {
            var b = bombs[i];
            var fromY = b.Y;
            b.Vy = Math.Min(b.Vy + (b.Mega ? 0.14f : 0.1f), 3.2f);
            b.Y += b.Vy;
            trails.AddPath((int)b.X - 1, (int)fromY, (int)b.X - 1, (int)b.Y, 3, 2,
                b.Mega ? Color.FromArgb(255, 140, 40) : Color.FromArgb(120, 120, 140), 5);

            if (blimp != null && b.X >= blimp.X - 1 && b.X <= blimp.X + 9 && b.Y + 3 >= blimp.Y && b.Y <= blimp.Y + 3)
            {
                PopBlimp(byBomb: true);
                bombs.RemoveAt(i);
                continue;
            }

            var column = City.ColumnAt(b.X);
            if (b.Y + 3 >= City.TopY(column))
            {
                bombs.RemoveAt(i);
                Impact(b, column);
            }
        }
    }

    private void Impact(Bomb b, int column)
    {
        if (City.Floors(column) == 0)
        {
            // Into the grass or the rubble.
            dust.Burst(b.X - 2, City.GroundY - 2, 5, 2, Color.FromArgb(150, 110, 60), 8);
            debris.Burst(b.X - 1, City.GroundY - 2, 3, 2, Color.FromArgb(255, 160, 40), 5);
            shake.Start(3, 1, sidewaysOnly: true);
            Sfx.Play(Sfx.Thud, 0.5f);
            if (CanBomb)
            {
                if (streak >= 3) pops.Add("MISS", b.X, City.GroundY - 10, Color.FromArgb(160, 160, 160), 20);
                streak = 0;
                missesThisLevel++;
            }
            return;
        }

        var before = Multiplier;
        if (CanBomb) streak++;
        if (b.Mega)
        {
            var points = Demolish(column, 999);
            chain.Add((column - 1, City.BombPower, Steps + 5));
            chain.Add((column + 1, City.BombPower, Steps + 5));
            var ring = new Ring(column * City.ColumnWidth + 3, City.TopY(column), 1.8f, 26)
            {
                Color = Color.FromArgb(255, 200, 40), AltColor = Color.FromArgb(230, 60, 20),
            };
            rings.Add(ring);
            flash.Start(3, Color.FromArgb(70, 40, 10));
            shake.Start(14, 2);
            hitStop.Trigger(3);
            Sfx.Play(Sfx.BigExplosion);
            Award(points, column, "MEGA");
        }
        else
        {
            var points = Demolish(column, City.BombPower);
            shake.Start(5, 1);
            Sfx.PlayVaried(points > 0 ? Sfx.Explosion : Sfx.Clang, 0.7f);
            Award(points, column, null);
        }

        if (Multiplier > before) Sfx.Play(Sfx.Combo);
        if (Multiplier > before) pops.Add($"X{Multiplier}", column * City.ColumnWidth + 3, City.TopY(column) - 12, Gold, 26);
        if (CanBomb && streak > 0 && streak % 12 == 0 && Megas < MaxMegas)
        {
            Megas++;
            Sfx.Play(Sfx.PowerUp);
            pops.Add("MEGA+", 32, 20, Color.FromArgb(255, 120, 40), 34);
        }
    }

    private void Award(int points, int column, string? label)
    {
        if (points <= 0) return;
        var total = points * Multiplier;
        Score += total;
        pops.Add(label != null ? $"{label} +{total}" : $"+{total}", column * City.ColumnWidth + 3, City.TopY(column) - 6, Color.White, 24);
    }

    /// <summary>Knocks floors off a column with shattering and fire. Returns the points, before the multiplier.</summary>
    private int Demolish(int column, int power)
    {
        if (column is < 0 or >= City.Columns || City.Floors(column) == 0) return 0;
        var topBefore = City.TopY(column);
        var removed = City.Blast(column, power);
        var x = column * City.ColumnWidth;
        var points = 0;
        for (var i = 0; i < removed.Count; i++)
        {
            var y = topBefore + i * City.FloorHeight;
            var material = removed[i];
            points += City.Points(material);
            debris.Shatter(x, y, City.BuildingWidth, City.FloorHeight, Walls[material]);
            if (material == Material.Fuel)
            {
                // Fuel tanks go up and take the neighbours with them, a moment later.
                ChainBlasts++;
                Sfx.PlayVaried(Sfx.SmallExplosion, 0.7f);
                chain.Add((column - 1, City.BombPower, Steps + 7));
                chain.Add((column + 1, City.BombPower, Steps + 7));
                rings.Add(new Ring(x + 3, y + 2, 1.4f, 14) { Color = Color.FromArgb(255, 150, 30), AltColor = Color.FromArgb(200, 40, 20) });
                debris.Burst(x, y - 2, City.BuildingWidth, 4, Color.FromArgb(255, 210, 60), 14);
                pops.Add("CHAIN!", x + 3, y - 12, Color.FromArgb(255, 150, 30), 30);
                shake.Start(8, 2);
            }
        }
        if (removed.Count > 0)
        {
            debris.Burst(x, City.TopY(column) - 3, City.BuildingWidth, 3, Color.FromArgb(255, 150, 30), 8);
            debris.Burst(x + 1, City.TopY(column) - 2, City.BuildingWidth - 2, 2, Color.FromArgb(255, 230, 120), 4);
        }
        else
        {
            // Too tough for what was left of the blast: sparks off the steel.
            debris.Burst(x + 1, topBefore - 1, City.BuildingWidth - 2, 1, Color.FromArgb(255, 255, 200), 6);
        }
        if (City.Floors(column) == 0)
        {
            rubble[column] = true;
            burnUntil[column] = Steps + 40;
        }
        else burnUntil[column] = Steps + 75;
        return points;
    }

    private void UpdateChain()
    {
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            var (column, power, at) = chain[i];
            if (Steps < at) continue;
            chain.RemoveAt(i);
            var points = Demolish(column, power);
            if (points > 0) Award(points, column, null);
        }
    }

    private void UpdateBurning()
    {
        for (var c = 0; c < City.Columns; c++)
        {
            if (burnUntil[c] <= Steps) continue;
            var x = c * City.ColumnWidth + 1 + random.Next(City.BuildingWidth - 2);
            var y = City.TopY(c) - 1;
            if (Steps % 2 == 0) smoke.Add(x, y, 0, -0.35f, random.Next(3) == 0 ? Color.FromArgb(255, 200, 60) : Color.FromArgb(240, 90, 20), 6);
            if (Steps % 5 == 0) smoke.Add(x, y - 1, (float)random.NextDouble() * 0.3f - 0.1f, -0.25f, Color.FromArgb(70, 70, 75), 40);
        }
    }

    // ---- The blimp: a bonus target that drifts across below the plane -------------------------

    private void UpdateBlimp()
    {
        if (blimp == null)
        {
            if (Level < 2 || Steps < nextBlimpAt) return;
            var low = (int)planeY + 14;
            if (low > 38) { nextBlimpAt = Steps + 300; return; }
            blimp = new Blimp { X = 64, Y = random.Next(low, 39) };
            return;
        }
        if (!DriftBlimp()) return;
        if (planeX + 12 >= blimp.X && planeX <= blimp.X + 8 && planeY + 3 >= blimp.Y && planeY <= blimp.Y + 3) PopBlimp(byBomb: false);
    }

    /// <summary>Moves the blimp along; false once it has gone off the left edge.</summary>
    private bool DriftBlimp()
    {
        blimp!.X -= 0.3f;
        if (blimp.X >= -10) return true;
        blimp = null;
        nextBlimpAt = Steps + 360 + random.Next(240);
        return false;
    }

    private void PopBlimp(bool byBomb)
    {
        if (blimp == null) return;
        debris.Shatter((int)blimp.X, (int)blimp.Y, 9, 3, Art.BlimpPalette['g']);
        rings.Add(new Ring(blimp.X + 4, blimp.Y + 1, 1.5f, 12) { Color = Color.White, AltColor = Color.FromArgb(230, 40, 40) });
        Sfx.Play(byBomb ? Sfx.Bonus : Sfx.Explosion);
        if (byBomb)
        {
            BlimpsHit++;
            Score += 250 * Multiplier;
            pops.Add($"+{250 * Multiplier}", blimp.X + 4, blimp.Y - 6, Gold, 30);
            if (Megas < MaxMegas)
            {
                Megas++;
                pops.Add("MEGA+", blimp.X + 4, blimp.Y + 2, Color.FromArgb(255, 120, 40), 34);
            }
        }
        blimp = null;
        nextBlimpAt = Steps + 450 + random.Next(300);
    }

    // ---- Crashing, and the pilot's parachute ---------------------------------------------------

    private void Crash(int column)
    {
        Crashes++;
        Lives--;
        Sfx.Play(Sfx.Crash);
        Sfx.Play(Sfx.BigExplosion, 0.7f);
        streak = 0;
        var x = (int)planeX;
        var y = (int)planeY;
        debris.Shatter(x, y + 2, Art.PlaneWidth, 2, Art.Palette['b'], pushX: speed);
        debris.Shatter(x + 1, y + 3, 11, 1, Art.Palette['s'], pushX: speed);
        debris.Burst(x + 4, y, 8, 4, Color.FromArgb(255, 160, 30), 18, speed);
        rings.Add(new Ring(x + 9, y + 2, 1.6f, 18) { Color = Color.FromArgb(255, 220, 80), AltColor = Color.FromArgb(230, 60, 20) });
        Demolish(column, 2);
        flash.Start(3, Color.FromArgb(40, 14, 4));
        shake.Start(16, 2);
        hitStop.Trigger(5);
        bombs.Clear();

        // The pilot bails out.
        Pilot = PilotMode.Ejecting;
        pilotX = Math.Clamp(planeX + 7, 1, 61);
        pilotY = planeY - 1;
        pilotVx = -0.25f;
        pilotVy = -1.2f;
        planeX = -100;
        SetPhase(Phase.Crashed);
    }

    private void Crashed()
    {
        var landed = Pilot is PilotMode.Standing || InPhase > 400;
        if (!landed) return;
        if (Pilot == PilotMode.Standing && pilotTimer < 45) return;

        if (Lives <= 0)
        {
            SetPhase(Phase.Over);
            return;
        }

        // A new plane: the pilot wanders off.
        pops.Add(Lives == 1 ? "LAST PLANE" : $"{Lives} PLANES LEFT", 32, 26, Color.White, 50);
        Pilot = PilotMode.Walking;
        pilotFacing = pilotX < 32 ? -1 : 1;
        pilotTimer = 0;
        planeX = -Art.PlaneWidth;
        planeY = CruiseY;
        bombs.Clear();
        SetPhase(Phase.Flying);
    }

    /// <summary>The row the pilot's head is on when his feet are on whatever's under him.</summary>
    private float StandY(float x) => City.TopY(City.ColumnAt(x)) - 4;

    private void UpdatePilot()
    {
        pilotTimer++;
        switch (Pilot)
        {
            case PilotMode.Ejecting:
                pilotVy += 0.1f;
                pilotX += pilotVx;
                pilotY += pilotVy;
                if (pilotVy > 0.2f) { Pilot = PilotMode.Chute; pilotTimer = 0; Sfx.Play(Sfx.Whoosh, 0.6f); }
                break;
            case PilotMode.Chute:
                pilotX = Math.Clamp(pilotX + MathF.Sin(pilotTimer * 0.08f) * 0.25f, 3, 60);
                pilotY += 0.32f;
                if (pilotY >= StandY(pilotX))
                {
                    pilotY = StandY(pilotX);
                    Pilot = PilotMode.Standing;
                    pilotTimer = 0;
                    dust.Burst(pilotX - 1, pilotY + 3, 3, 1, Color.FromArgb(150, 110, 60), 4);
                }
                break;
            case PilotMode.Standing:
            case PilotMode.Walking:
            case PilotMode.Cheer:
                if (Pilot == PilotMode.Walking) Walk();
                if (Pilot == PilotMode.Walking && (pilotX < -4 || pilotX > 66)) { Pilot = PilotMode.Hidden; break; }
                Ground();
                if (Pilot == PilotMode.Cheer && pilotY >= StandY(pilotX) && pilotJumps > 0 && pilotTimer % 16 == 0)
                {
                    pilotJumps--;
                    pilotVy = -1.1f;
                }
                break;
            case PilotMode.ClimbOut:
                // Up out of the cockpit to stand on the plane.
                pilotY = Math.Max(planeY - 4, pilotY - 0.35f);
                if (pilotTimer >= 16)
                {
                    Pilot = PilotMode.Hop;
                    pilotFacing = planeX + 20 < 62 ? 1 : -1;
                    pilotVx = pilotFacing * (pilotFacing > 0 ? 0.55f : 0.75f);
                    pilotVy = -1.3f;
                    pilotTimer = 0;
                }
                break;
            case PilotMode.Hop:
                pilotVy += 0.12f;
                pilotX += pilotVx;
                pilotY += pilotVy;
                if (pilotVy > 0 && pilotY >= StandY(pilotX))
                {
                    pilotY = StandY(pilotX);
                    Pilot = PilotMode.Cheer;
                    pilotJumps = 3;
                    pilotTimer = 1;
                    pilotVy = 0;
                    dust.Burst(pilotX - 1, pilotY + 3, 3, 1, Color.FromArgb(150, 110, 60), 4);
                }
                break;
            case PilotMode.Boarding:
                // Back to the plane, then down into the cockpit.
                var cockpit = planeX + 7;
                if (MathF.Abs(pilotX - cockpit) > 0.6f)
                {
                    pilotFacing = pilotX < cockpit ? 1 : -1;
                    pilotX += pilotFacing * 0.6f;
                    pilotTimer = 0;
                    Ground();
                }
                else if (pilotTimer < 8)
                {
                    // Up onto the plane...
                    pilotX = cockpit;
                    pilotY = Math.Max(planeY - 4, pilotY - 1);
                }
                else
                {
                    // ...and down into the seat.
                    pilotY += 0.35f;
                    if (pilotY >= planeY + 1) Pilot = PilotMode.Hidden;
                }
                break;
        }
    }

    /// <summary>Walks towards the edge, stepping up kerbs but not climbing walls; boxed in, he stays put and waves.</summary>
    private void Walk()
    {
        var next = pilotX + pilotFacing * 0.45f;
        if (StandY(next + pilotFacing) < pilotY - 2)
        {
            pilotFacing = -pilotFacing;
            next = pilotX + pilotFacing * 0.45f;
            if (StandY(next + pilotFacing) < pilotY - 2)
            {
                Pilot = PilotMode.Standing;
                return;
            }
        }
        pilotX = next;
    }

    /// <summary>Gravity for a pilot on his feet: drops when what's under him goes, climbs onto ledges.</summary>
    private void Ground()
    {
        var floor = StandY(pilotX);
        if (pilotVy < 0 || pilotY < floor)
        {
            pilotVy += 0.15f;
            pilotY += pilotVy;
            if (pilotY >= floor) { pilotY = floor; pilotVy = 0; }
        }
        else
        {
            pilotY = floor;
            pilotVy = 0;
        }
    }

    // ---- Landing, celebrating and taking off ---------------------------------------------------

    private int altitudeBonus;

    private void StartLanding()
    {
        SetPhase(Phase.Landing);
        landing = LandingStage.WaitWrap;
        blimp = null;
        var passesLeft = (int)((GroundPlaneY - planeY) / Descent);
        altitudeBonus = passesLeft * 25 * Level;
        pops.Add("CITY CLEARED!", 32, 22, Gold, 60);
        Sfx.Play(Sfx.BigClear);
        flash.Start(2, Color.FromArgb(50, 40, 10));
        if (planeX < -6) { landing = LandingStage.Glide; glideStartY = planeY; }
    }

    private void Land()
    {
        propSpin += Math.Max(0.15f, speed);
        switch (landing)
        {
            case LandingStage.WaitWrap:
                planeX += speed;
                if (planeX >= 64)
                {
                    planeX = -Art.PlaneWidth;
                    glideStartY = planeY;
                    landing = LandingStage.Glide;
                }
                break;
            case LandingStage.Glide:
                planeX += speed;
                var t = Math.Clamp((planeX + Art.PlaneWidth) / (TouchdownX + Art.PlaneWidth), 0, 1);
                var s = t * t * (3 - 2 * t);
                planeY = glideStartY + (GroundPlaneY - glideStartY) * s;
                if (t > 0.45f && !gearDown)
                {
                    gearDown = true;
                    Sfx.Play(Sfx.Click);
                    shake.Start(2, 1, sidewaysOnly: true);
                }
                if (t >= 1)
                {
                    planeY = GroundPlaneY;
                    landing = LandingStage.Roll;
                    pilotTimer = 0;
                    dust.Burst(planeX + 2, City.GroundY - 2, 9, 2, Color.FromArgb(170, 130, 70), 12, -0.5f);
                    shake.Start(5, 1, sidewaysOnly: true);
                    Sfx.Play(Sfx.Land);
                    phaseStep = Steps;
                }
                break;
            case LandingStage.Roll:
                // A bounce on touchdown, then the brakes.
                planeY = GroundPlaneY - (InPhase is >= 3 and < 7 ? 1 : 0);
                if (InPhase == 7) dust.Burst(planeX + 2, City.GroundY - 1, 9, 1, Color.FromArgb(170, 130, 70), 6, -0.5f);
                planeX += speed;
                speed = Math.Max(0, speed * 0.94f - 0.012f);
                if (planeX > 46) speed = Math.Max(0, speed - 0.06f);
                if (speed > 0.3f && Steps % 3 == 0) dust.Add(planeX + 3, City.GroundY - 1, -0.4f, -0.3f, Color.FromArgb(150, 110, 60), 12);
                if (speed <= 0)
                {
                    landing = LandingStage.Stopped;
                    phaseStep = Steps;
                }
                break;
            case LandingStage.Stopped:
                if (InPhase >= 14)
                {
                    Landings++;
                    SetPhase(Phase.Celebrate);
                    Pilot = PilotMode.ClimbOut;
                    pilotX = planeX + 7;
                    pilotY = planeY + 1;
                    pilotTimer = 0;
                }
                break;
        }
    }

    private void Celebrate()
    {
        propSpin += 0.05f;
        if (InPhase == 30)
        {
            Score += altitudeBonus;
            pops.Add($"HEIGHT +{altitudeBonus}", 32, 30, Color.White, 50);
            Sfx.Play(Sfx.Score);
        }
        if (InPhase == 60 && missesThisLevel == 0)
        {
            var perfect = 500 * Level;
            Score += perfect;
            pops.Add($"PERFECT +{perfect}", 32, 38, Gold, 50);
            Sfx.Play(Sfx.Bonus);
        }
        if (InPhase is 24 or 44 or 64 or 84)
        {
            Firework();
            Sfx.PlayVaried(Sfx.Pop, 0.6f);
        }

        var skip = InPhase > 40 && Steps - greenPressedAt <= 2;
        if ((InPhase >= 110 || skip) && Pilot is not (PilotMode.Boarding or PilotMode.Hidden))
        {
            Pilot = PilotMode.Boarding;
            pilotTimer = 0;
        }
        if (Pilot == PilotMode.Hidden && InPhase > 20)
        {
            if (Megas < MaxMegas) Megas++;
            SetPhase(Phase.Takeoff);
        }
    }

    private void Firework()
    {
        var x = random.Next(10, 54);
        var y = random.Next(12, 30);
        var colors = new[] { Color.FromArgb(255, 80, 80), Color.FromArgb(80, 255, 120), Color.FromArgb(90, 160, 255), Color.FromArgb(255, 210, 60), Color.FromArgb(230, 90, 255) };
        var color = colors[random.Next(colors.Length)];
        rings.Add(new Ring(x, y, 0.9f, 7) { Color = color, AltColor = ColorFx.Dim(color, 0.4f) });
        for (var i = 0; i < 14; i++)
        {
            var angle = i * MathF.PI * 2 / 14;
            sparks.Add(x, y, MathF.Cos(angle) * 0.7f, MathF.Sin(angle) * 0.7f - 0.2f, color, 26);
        }
    }

    private void Takeoff()
    {
        propSpin += Math.Min(1, 0.1f + InPhase * 0.04f);
        if (InPhase < 12) return;
        if (InPhase == 12) Sfx.Play(BlitzSounds.Takeoff);
        speed = Math.Min(2.2f, speed + 0.08f);
        planeX += speed;
        if (speed > 1.1f) planeY = Math.Max(CruiseY, planeY - (speed - 1f) * 0.6f);
        if (planeY < GroundPlaneY - 2) gearDown = false;
        if (speed < 1f && Steps % 3 == 0) dust.Add(planeX + 3, City.GroundY - 1, -0.5f, -0.3f, Color.FromArgb(150, 110, 60), 12);
        if (planeX >= 64)
        {
            Sfx.Play(Sfx.LevelUp);
            NextLevel();
        }
    }
}
