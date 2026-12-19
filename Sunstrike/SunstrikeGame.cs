using System.Diagnostics;
using Core;
using Core.Display;
using Core.Scores;
using Core.Sounds;
using Sunstrike.Bits;

namespace Sunstrike;

/// <summary>
/// Sunstrike: a behind-the-jet air combat game in pseudo-3D, lit like the newer games: the sky and
/// ground are worked out pixel by pixel from the camera, and the sun, explosions, missiles and flares
/// light everything around them. A sortie is six stages: Sunset Strait, Stormwall, Red Canyon, Night
/// Harbour, Aurora Reach and Thin Air. Each has waves, a tanker, a boss and a carrier landing (the last
/// a finale instead). Stages you've reached can be picked at the start; after the last jet goes down you
/// can continue from the stage's start, with the score it began with.
///
/// Stick flies (up climbs). Red, held, fires the guns. Green fires missiles at everything locked on
/// (up to four; targets lock by staying near the gunsight). Blue does a barrel roll that shakes off
/// missiles and drops flares. Yellow pauses, as everywhere. Three jets; one hit downs a jet; a PERFECT
/// landing earns one back.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate,
/// apart from short slow-motion beats when a boss goes down or a full volley hits.
/// </summary>
public sealed class SunstrikeGame : IPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = Flight.TicksPerSecond;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int EndTicks = 200, ContinueTicks = 10 * TicksPerSecond;
    private readonly Func<double> clockMs;
    private readonly List<FlightEvent> events = new();
    private readonly View view;
    private readonly int seed;
    private readonly MusicLoop music = new();
    private double lastMs = double.NaN, accumulatedMs;
    private int endIn = -1, gunSoundAt = -100, lockSoundAt = -100, continueIn = -1, slowFor, slowDelay;
    private float slowScale = 1;
    // Input, latched between frames and used on the next tick.
    private int dx, dy;
    private bool gun, missileTap, rollTap, missileWas, rollWas, redWas = true, upWas, downWas;
    private (bool R, bool G, bool B, bool Y) lightsShown = (true, true, true, true);
    private int lightsWrittenAt = -100;

    // The stage picker before play.
    private bool picking;
    private int choice, unlocked = 1, previewTick;
    private Flight? preview;

    public SunstrikeGame(Func<double>? clockMs = null, int? seed = null, int? startStage = null, bool offerPicker = true)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        this.seed = seed ?? Environment.TickCount;
        unlocked = startStage.HasValue ? Stages.All.Length : LoadUnlocked();
        choice = startStage ?? unlocked - 1;
        Flight = new Flight(this.seed, startStage ?? 0);
        view = new View(new Random(this.seed + 1));
        picking = offerPicker && !startStage.HasValue && unlocked > 1;
        if (picking) MakePreview();
    }

    /// <summary>The world, for tests and tools.</summary>
    public Flight Flight { get; private set; }

    public bool Picking => picking;
    public bool OfferingContinue => continueIn >= 0;
    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "sunstrike-1p";
    public string HighScoreTitle => "SUNSTRIKE";
    public int FinalScore => Flight.Score;

    // ---------- Stages reached ----------

    private static string UnlockFile => Path.Combine(Path.GetDirectoryName(HighScoreTable.Directory)!, "sunstrike-stage.txt");

    private static int LoadUnlocked()
    {
        try
        {
            return File.Exists(UnlockFile) && int.TryParse(File.ReadAllText(UnlockFile).Trim(), out var s) ? Math.Clamp(s, 1, Stages.All.Length) : 1;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    private void SaveUnlocked(int reached)
    {
        if (reached <= unlocked) return;
        unlocked = reached;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UnlockFile)!);
            File.WriteAllText(UnlockFile, reached.ToString());
        }
        catch (Exception e)
        {
            Console.WriteLine($"Sunstrike: couldn't save the stage reached: {e.Message}");
        }
    }

    private void MakePreview()
    {
        preview = new Flight(seed + choice, choice);
        previewTick = 0;
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        dy = stick.IsUp() ? 1 : stick.IsDown() ? -1 : 0;
        gun = buttons.IsRedPushed();
        var missile = buttons.IsGreenPushed();
        var roll = buttons.IsBluePushed();
        bool greenTap = missile && !missileWas, redTap = gun && !redWas, upTap = dy > 0 && !upWas, downTap = dy < 0 && !downWas;
        if (missile && !missileWas) missileTap = true;
        if (roll && !rollWas) rollTap = true;
        missileWas = missile;
        rollWas = roll;
        redWas = gun;
        upWas = dy > 0;
        downWas = dy < 0;

        if (picking)
        {
            missileTap = rollTap = false;
            if (upTap && choice > 0) { choice--; MakePreview(); Sfx.Play(Sfx.Arcade.MenuMove); }
            if (downTap && choice < unlocked - 1) { choice++; MakePreview(); Sfx.Play(Sfx.Arcade.MenuMove); }
            if (greenTap)
            {
                picking = false;
                Flight = new Flight(seed, choice);
                Sfx.Play(Sfx.Select);
            }
            Lights(console, (false, true, false, false));
            return;
        }

        if (continueIn >= 0)
        {
            missileTap = rollTap = false;
            if (greenTap)
            {
                continueIn = -1;
                endIn = -1;
                Flight.Continue();
                Sfx.Play(Sfx.Arcade.GameStart);
            }
            else if (redTap) continueIn = 0;
            Lights(console, (true, (continueIn / 15) % 2 == 0, false, false));
            return;
        }

        // Red: guns. Green: missiles, flashing when something's locked. Blue: the roll is ready.
        // All four strobe when a missile is closing in. Written only when they change, or twice a second.
        var f = Flight;
        var tick = f.Tick;
        var on = f.Flying && f.Stage != Stage.Intro;
        var warn = on && f.EnemyShots.Any(s => s.Missile && s.Z - f.T < 70);
        (bool R, bool G, bool B, bool Y) lights = warn
            ? (tick / 6 % 2 == 0, tick / 6 % 2 == 1, tick / 6 % 2 == 0, tick / 6 % 2 == 1)
            : (on, on && f.Missiles > 0 && (f.LockCount == 0 || tick / 5 % 2 == 0), on && f.RollCool == 0, false);
        Lights(console, lights);
    }

    private void Lights(IPlayerConsole console, (bool R, bool G, bool B, bool Y) lights)
    {
        var tick = Flight.Tick + previewTick;
        if (lights == lightsShown && tick - lightsWrittenAt < TicksPerSecond / 2 && tick >= lightsWrittenAt) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: lights.B, yellow: lights.Y);
        lightsShown = lights;
        lightsWrittenAt = tick;
    }

    // ---------- Time ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - TickMs;
        var dt = Math.Min(200, now - lastMs);
        lastMs = now;
        accumulatedMs += dt * (slowFor > 0 && slowDelay == 0 ? slowScale : 1);
        var ticks = (int)(accumulatedMs / TickMs);
        accumulatedMs -= ticks * TickMs;
        for (var i = 0; i < Math.Min(ticks, 8); i++) Tick();
        if (picking) music.Play(SunstrikeMusic.StageSongs[choice % SunstrikeMusic.StageSongs.Length], 0, 0.4f);
        else if (State == GameOverState.None && SunstrikeMusic.For(Flight) is { } m) music.Play(m.Song, m.Intensity);
    }

    private void Tick()
    {
        if (picking)
        {
            // A live look at the chosen stage: its sky, the jet cruising, until the waves would start.
            previewTick++;
            events.Clear();
            preview!.Step(new FlightInput { Dx = previewTick / 90 % 3 - 1 }, events);
            view.Tick(preview, events);
            if (preview.StageTick > 200) MakePreview();
            view.Thunder = view.Burst = false;
            return;
        }

        events.Clear();
        var input = new FlightInput { Dx = dx, Dy = dy, Gun = gun, Missile = missileTap, Roll = rollTap };
        missileTap = rollTap = false;
        if (!Flight.Over) Flight.Step(input, events);
        else Flight.Tick++;
        foreach (var e in events) PlaySound(e);
        view.Tick(Flight, events);
        if (view.Thunder) { Sfx.Play(Sfx.BigExplosion, 0.45f, 0.55f); view.Thunder = false; }
        if (view.Burst) { Sfx.PlayVaried(Sfx.Pop, 0.6f, 0.2f); Sfx.Play(Sfx.SmallExplosion, 0.35f, 1.4f); view.Burst = false; }

        if (slowDelay > 0) slowDelay--;
        else if (slowFor > 0) slowFor--;

        if (Flight.Stage == Stage.Lost && continueIn < 0 && endIn < 0) continueIn = ContinueTicks + 60;
        if (continueIn > 0)
        {
            continueIn--;
            if (continueIn % TicksPerSecond == 0 && continueIn <= ContinueTicks) Sfx.Play(Sfx.Tick, 0.7f);
        }
        if (continueIn == 0)
        {
            continueIn = -1;
            endIn = 1;
        }
        if (Flight.Stage == Stage.Done && endIn < 0) endIn = 180;
        if (endIn > 0 && --endIn == 0 && State == GameOverState.None) State = GameOverState.EndOfGame;
    }

    private void Slow(float scale, int ticks, int delay = 0)
    {
        slowScale = scale;
        slowFor = ticks;
        slowDelay = delay;
    }

    private static readonly Sound[] StageTunes =
    {
        Sfx.Arcade.GameStart,
        Sound.Notes("A4:0.5 A4:0.5 E5:1 D5:0.5 C5:1.5", 0.07, Wave.Square, 0.16f, 0.6),
        Sound.Notes("D5:0.5 F5:0.5 A5:0.5 G5:0.5 F5:0.5 D5:1.5", 0.065, Wave.Square, 0.16f, 0.6),
        Sound.Notes("E4:0.5 G4:0.5 B4:1 A4:0.5 E5:1.5", 0.075, Wave.Pulse25, 0.16f, 0.6),
        Sound.Notes("C6:0.5 G5:0.5 E6:0.5 C6:0.5 G6:2", 0.07, Wave.Triangle, 0.3f, 0.7),
        Sound.Notes("C5:0.5 G5:0.5 C6:0.5 D6:0.5 E6:0.5 G6:0.5 C7:2", 0.06, Wave.Square, 0.16f, 0.6),
    };

    private void PlaySound(FlightEvent e)
    {
        var tick = Flight.Tick;
        switch (e.Kind)
        {
            case Ev.Gun when tick - gunSoundAt >= 6: gunSoundAt = tick; Sfx.PlayVaried(Sfx.Shoot, 0.4f); break;
            case Ev.PlayerMissile: Sfx.Play(Sfx.Launch, 0.6f); break;
            case Ev.Locked when tick - lockSoundAt >= 20: lockSoundAt = tick; Sfx.Play(Sfx.Tick, 0.8f, 1.4f); break;
            case Ev.Kill: Sfx.PlayVaried(Sfx.Explosion, 0.6f); break;
            case Ev.BoatKill: Sfx.PlayVaried(Sfx.SmallExplosion, 0.8f); break;
            case Ev.Damage: Sfx.PlayVaried(Sfx.Hit, 0.4f); break;
            case Ev.ShotDown: Sfx.Play(Sfx.Pop, 0.6f); break;
            case Ev.BossBlast: Sfx.PlayVaried(Sfx.SmallExplosion, 0.6f); break;
            case Ev.BossDown: Sfx.Play(Sfx.BigExplosion); Slow(0.3f, 75); break;
            case Ev.BossEscaped: Sfx.Play(Sfx.PowerDown); break;
            case Ev.PlayerHit: Sfx.Play(Sfx.Die); break;
            case Ev.Respawn: Sfx.Play(Sfx.Spawn, 0.7f); break;
            case Ev.EnemyMissile: Sfx.Play(Sfx.Warning, 0.6f); break;
            case Ev.Launch: Sfx.Play(Sfx.Launch, 0.5f, 0.7f); Sfx.Play(Sfx.Warning, 0.4f); break;
            case Ev.Flak: Sfx.Play(Sfx.EnemyShot, 0.5f); break;
            case Ev.Refuel: Sfx.Play(Sfx.Pickup); break;
            case Ev.Roll: Sfx.Play(Sfx.Whoosh, 0.7f); break;
            case Ev.Touchdown: Sfx.Play(Sfx.BigClear); break;
            case Ev.WaveOff: Sfx.Play(Sfx.Error); break;
            case Ev.HookSpark when tick % 9 == 0: Sfx.Play(Sfx.Scrape, 0.8f); break;
            case Ev.Scrape: Sfx.PlayVaried(Sfx.Scrape, 0.9f); break;
            case Ev.ArchWarn: Sfx.Play(Sfx.Alarm, 0.6f); break;
            case Ev.ArchPass: Sfx.Play(Sfx.Whoosh, 0.9f, 1.4f); Sfx.Play(Sfx.Coin, 0.5f); break;
            case Ev.Spotted: Sfx.Play(Sfx.Alarm, 0.8f); break;
            case Ev.Volley: Sfx.Play(Sfx.Combo, 0.8f); Slow(0.45f, 40, 22); break;
            case Ev.Chain: Sfx.Play(Sfx.Combo, 0.5f, 1 + Math.Min(7, e.Value) * 0.08f); break;
            case Ev.Medal: Sfx.Play(Sfx.Coin, 0.6f, 1 + e.Value * 0.15f); break;
            case Ev.ExtraJet: Sfx.Play(Sfx.ExtraLife, 0.8f); break;
            case Ev.StageStart: Sfx.Play(StageTunes[Math.Clamp(e.Value, 0, StageTunes.Length - 1)]); SaveUnlocked(e.Value + 1); break;
            case Ev.Victory: Sfx.Play(Sfx.Bonus); break;
        }
    }

    public void Draw(IDisplay display)
    {
        if (picking && preview != null) view.DrawPicker(display, preview, choice, unlocked);
        else if (continueIn >= 0) view.DrawContinue(display, Flight, Math.Max(0, Math.Min(9, continueIn / TicksPerSecond)));
        else view.Draw(display, Flight);
    }
}
