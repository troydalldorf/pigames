using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Scores;
using Core.Sounds;
using LunarLander.Bits;

namespace LunarLander;

public enum LunarLanderMode
{
    /// <summary>Three landers, moon after moon, harder each time round.</summary>
    Solo,
    /// <summary>Two pilots take turns on the same five moons; the bigger total wins.</summary>
    Versus,
}

public enum LanderPhase { Intro, Flying, Landed, Crashed }

/// <summary>
/// Lunar Lander: bring a lander down on a pad, slowly, upright, before the fuel runs out. The stick
/// turns it; Green (or stick up) fires the engine; Red is the abort burn, which swings it upright on
/// full power at a heavy cost in fuel. The camera pulls in as the ground comes up. Pads pay x1 to x5,
/// a soft landing doubles it, and spare fuel is a bonus. Five moons, each with its own trouble (wind,
/// lava vents, a slot canyon), then round again with stronger gravity and less fuel.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public partial class LunarLanderGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = LunarRules.TicksPerSecond;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int IntroTicks = 130, LandedTicks = 330, CrashTicks = 210, SkipAfter = 150, StartShips = 3;
    public const int VersusMoons = Moon.Kinds;

    private readonly LunarLanderMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Pilot[] pilots;
    private readonly List<int> seeds = new();
    private readonly List<(CraftEvent Event, float X, float Y)> events = new();
    private readonly MoonFx fx;
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, active, phaseTicks, stop;
    private Moon moon = null!;
    private Craft craft = null!;
    private bool gameOverPending, roundBanner;
    private int thrustSoundAt = -100, alarmAt = -100;

    // Landing results, for the tally.
    private int award, fuelBonus;
    private bool extraShip;

    public LunarLanderGame(LunarLanderMode mode = LunarLanderMode.Solo, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        fx = new MoonFx(this.random);
        pilots = Versus ? new[] { new Pilot(0), new Pilot(1) } : new[] { new Pilot(0) };
        StartAttempt();
    }

    private bool Versus => mode == LunarLanderMode.Versus;
    private Pilot Current => pilots[active];

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "lunar-lander-1p";
    public string HighScoreTitle => "LUNAR LANDER";
    /// <summary>The score; 2P has no table (a score of 0 never qualifies).</summary>
    public int FinalScore => Versus ? 0 : pilots[0].Score;

    // Read-only views, for tests and tools.
    public LanderPhase Phase { get; private set; }
    public Craft Craft => craft;
    public Moon Moon => moon;
    public int Active => active;
    public int Ticks => tick;
    public int Score(int player) => pilots[player].Score;
    public int Ships => pilots[0].Ships;
    public int MoonNumber(int player) => pilots[player].MoonIndex;
    public int Landings(int player) => pilots[player].Landings;
    public int Perfects(int player) => pilots[player].Perfects;
    public float Wind => moon.WindAt(tick, craft.X, craft.Y + Craft.FootY);
    public IEnumerable<Particle> LavaBombs => fx.Particles.Where(p => p.Kind == Bit.Lava);

    private int SeedFor(int index)
    {
        while (seeds.Count <= index) seeds.Add(random.Next());
        return seeds[index];
    }

    private void StartAttempt()
    {
        var p = Current;
        moon = new Moon(p.MoonIndex, SeedFor(p.MoonIndex));
        craft = new Craft(moon, moon.FuelMax);
        fx.Clear();
        fx.DustColor = DustFor(moon.Kind);
        Phase = LanderPhase.Intro;
        phaseTicks = 0;
        SnapCamera();
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => ReadPilot(pilots[0], console);

    // In 2P the screen turns to face whoever is flying, so player 2's stick is read as it is.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (Versus) ReadPilot(pilots[1], console);
    }

    private void ReadPilot(Pilot p, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        p.Left = stick.IsLeft();
        p.Right = stick.IsRight();
        p.Thrust = buttons.IsGreenPushed() || stick.IsUp();
        p.Abort = buttons.IsRedPushed();
        var green = buttons.IsGreenPushed();
        if (green && !p.GreenWas) p.PendingSkip = true;
        p.GreenWas = green;

        // Green: engine (or "carry on" once a landing has been tallied). Red: abort; it flashes on low fuel.
        var mine = p.Id == active;
        var flying = mine && Phase == LanderPhase.Flying && craft.Flying;
        var low = flying && craft.Fuel > 0 && craft.Fuel < 20;
        var lights = (Red: flying && craft.Fuel > 0 && (!low || tick % 20 < 10),
            Green: (flying && craft.Fuel > 0) || (mine && Phase == LanderPhase.Landed && phaseTicks > SkipAfter && tick % 30 < 18));
        if (lights == p.LightsShown && tick - p.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: false, yellow: false);
        p.LightsShown = lights;
        p.LightsWrittenAt = tick;
    }

    // ---------- Ticks ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - TickMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var ticks = (int)(accumulatedMs / TickMs);
        accumulatedMs -= ticks * TickMs;
        for (var i = 0; i < Math.Min(ticks, 8) && State == GameOverState.None; i++) Tick();
    }

    private void Tick()
    {
        tick++;
        if (shake > 0) shake--;
        if (flash > 0) flash--;
        if (stop > 0)
        {
            stop--; // hit-stop: the world holds its breath for a moment after a crash
            return;
        }
        fx.Update(moon);
        UpdateVents();
        var p = Current;
        var skip = p.PendingSkip;
        foreach (var each in pilots) each.PendingSkip = false;
        phaseTicks++;

        switch (Phase)
        {
            case LanderPhase.Intro:
                if (phaseTicks >= IntroTicks || (skip && phaseTicks > 45))
                {
                    Phase = LanderPhase.Flying;
                    phaseTicks = 0;
                    roundBanner = false;
                }
                break;

            case LanderPhase.Flying:
                Fly(p);
                break;

            case LanderPhase.Landed:
                if (phaseTicks == 60) PlantFlag();
                if (phaseTicks >= LandedTicks || (skip && phaseTicks > SkipAfter)) Next(landed: true);
                break;

            case LanderPhase.Crashed:
                if (phaseTicks >= CrashTicks || (skip && phaseTicks > 100)) Next(landed: false);
                break;
        }
        UpdateCamera();
        foreach (var pilot in pilots)
            if (pilot.Shown != pilot.Score)
                pilot.Shown = Math.Min(pilot.Score, pilot.Shown + Math.Max(5, (pilot.Score - pilot.Shown) / 14));
    }

    private void Fly(Pilot p)
    {
        var wind = Wind;
        var input = new Controls { Left = p.Left, Right = p.Right, Thrust = p.Thrust, Abort = p.Abort };
        events.Clear();
        craft.Step(moon, input, wind, events);
        Exhaust();
        EngineSounds();
        foreach (var bomb in fx.Particles)
        {
            if (bomb.Kind != Bit.Lava || !craft.Flying) continue;
            var dx = Moon.Delta(craft.X, bomb.X);
            var dy = bomb.Y - craft.Y;
            if (dx * dx + dy * dy < 4.2f * 4.2f) craft.Crash(moon, "MAGMA", events);
        }
        foreach (var (e, x, y) in events) OnEvent(e, x, y);
    }

    private void OnEvent(CraftEvent e, float x, float y)
    {
        switch (e)
        {
            case CraftEvent.Landed:
                Land();
                break;
            case CraftEvent.Crashed:
                Explode();
                break;
            case CraftEvent.LowFuel:
                fx.Say("LOW FUEL", x, y - 9, Amber, 80);
                Sfx.Play(Sfx.Warning, 0.7f);
                break;
            case CraftEvent.Empty:
                fx.Say("NO FUEL", x, y - 9, Danger, 90);
                Sfx.Play(Sfx.Error);
                break;
            case CraftEvent.Abort:
                fx.AddRing(x, y, 12, Cyan, 50);
                fx.Say("ABORT", x, y - 9, Cyan, 50);
                Sfx.Play(Sfx.Whoosh);
                shake = Math.Max(shake, 6);
                break;
        }
    }

    private void Land()
    {
        var p = Current;
        var pad = craft.Pad!;
        landedPad = pad;
        Phase = LanderPhase.Landed;
        phaseTicks = 0;
        var gradeMult = craft.Grade switch { Grade.Perfect => 2f, Grade.Good => 1f, _ => 0.5f };
        award = (int)(100 * pad.Mult * gradeMult * (1 + 0.5f * moon.Round));
        fuelBonus = (int)MathF.Round(craft.Fuel * 3 / 5) * 5;
        p.Score += award + fuelBonus;
        p.Landings++;
        if (craft.Grade == Grade.Perfect) p.Perfects++;
        extraShip = false;

        // A sheet of dust blown out from under the gear, and the pad lights up.
        var dust = DustFor(moon.Kind);
        var hard = craft.Grade == Grade.Hard;
        for (var i = 0; i < 26; i++)
        {
            var side = i % 2 == 0 ? -1 : 1;
            fx.Add(Bit.Dust, craft.X + side * fx.Rand(2, 5), pad.Y - 0.4f, side * fx.Rand(6, hard ? 26 : 18), -fx.Rand(0, 5), dust, 30 + random.Next(30), 6);
        }
        fx.AddRing(craft.X, pad.Y - 1, pad.W * 0.9f, Ok, 30);
        if (hard)
        {
            shake = 10;
            for (var i = 0; i < 8; i++) fx.Add(Bit.Spark, craft.X + fx.Rand(-4, 4), pad.Y - 0.5f, fx.Rand(-14, 14), -fx.Rand(4, 14), Spark, 18, 30);
        }
        else shake = 3;
        var (text, color) = craft.Grade switch
        {
            Grade.Perfect => ("PERFECT", Gold),
            Grade.Good => ("NICE", Ok),
            _ => ("OOF", Amber),
        };
        fx.Say(text, craft.X, pad.Y - 14, color, 90);
        if (craft.Grade == Grade.Perfect) Sfx.Play(LunarLanderSounds.Perfect);
        else if (hard) Sfx.Play(Sfx.Thud);
        else Sfx.Play(LunarLanderSounds.Touchdown);
    }

    // The engine puffs while the stick or button holds it (rate-limited), and a low-fuel alarm beeps.
    private void EngineSounds()
    {
        if (!craft.Flying) return;
        if ((craft.Thrusting || craft.Aborting) && tick - thrustSoundAt >= TicksPerSecond / 7)
        {
            thrustSoundAt = tick;
            Sfx.PlayVaried(craft.Aborting ? LunarLanderSounds.AbortBurn : LunarLanderSounds.Engine, 1, 0.04f);
        }
        if (craft.Fuel > 0 && craft.Fuel < 20 && tick - alarmAt >= TicksPerSecond * 3 / 4)
        {
            alarmAt = tick;
            Sfx.Play(LunarLanderSounds.LowFuel);
        }
    }

    private void PlantFlag()
    {
        Sfx.Play(Sfx.Pickup);
        flagPlantedAt = tick;
        fx.AddRing(FlagX, landedPad!.Y - 4, 7, Current.Color, 24);
    }

    private void Explode()
    {
        Phase = LanderPhase.Crashed;
        phaseTicks = 0;
        stop = 4;
        shake = 22;
        flash = 7;
        var x = craft.X;
        var y = craft.Y;
        var vx = craft.ImpactVx * 0.35f;
        var vy = MathF.Min(0, craft.ImpactVy * -0.2f);
        Color[] parts = { Silver, Gold, GoldDark, Silver, Color.White, Leg };
        for (var i = 0; i < 16; i++)
        {
            var a = fx.Rand(-MathF.PI, 0);
            var speed = fx.Rand(8, 30);
            fx.Add(Bit.Debris, x + fx.Rand(-3, 3), y + fx.Rand(-3, 2), vx + MathF.Cos(a) * speed, vy + MathF.Sin(a) * speed, parts[i % parts.Length],
                200 + random.Next(120), moon.Gravity * 3, i < 5 ? 2 : 1);
        }
        for (var i = 0; i < 40; i++)
        {
            var a = fx.Rand(0, MathF.Tau);
            var speed = fx.Rand(10, 45);
            fx.Add(Bit.Spark, x, y, MathF.Cos(a) * speed, MathF.Sin(a) * speed - 8, i % 3 == 0 ? Color.White : i % 3 == 1 ? Flame1 : Flame2, 12 + random.Next(24), 25);
        }
        for (var i = 0; i < 6; i++)
            fx.Add(Bit.Glow, x + fx.Rand(-3, 3), y + fx.Rand(-3, 3), fx.Rand(-4, 4), -fx.Rand(2, 8), i % 2 == 0 ? Flame1 : Flame2, 40 + random.Next(30), 0, 4);
        var ground = moon.GroundAt(x);
        var dust = DustFor(moon.Kind);
        for (var i = 0; i < 24; i++)
            fx.Add(Bit.Dust, x + fx.Rand(-4, 4), ground - 0.5f, fx.Rand(-24, 24), -fx.Rand(2, 16), dust, 40 + random.Next(40), 10);
        fx.AddRing(x, y, 26, Flame1, 70);
        fx.AddRing(x, y, 16, Color.White, 45);
        Sfx.Play(Sfx.BigExplosion);
        fx.Say(craft.Cause, x, y - 12, Danger, 40); // a quick shout; the banner then spells it out
        if (!Versus && --Current.Ships <= 0) gameOverPending = true;
    }

    private void Next(bool landed)
    {
        var p = Current;
        if (Versus)
        {
            p.MoonIndex++;
            if (active == 1 && p.MoonIndex >= VersusMoons)
            {
                State = pilots[0].Score > pilots[1].Score ? GameOverState.Player1Wins
                    : pilots[1].Score > pilots[0].Score ? GameOverState.Player2Wins : GameOverState.Draw;
                return;
            }
            active = 1 - active;
        }
        else
        {
            if (gameOverPending)
            {
                State = GameOverState.EndOfGame;
                return;
            }
            if (landed)
            {
                p.MoonIndex++;
                if (p.MoonIndex % Moon.Kinds == 0)
                {
                    p.Ships++;
                    extraShip = true;
                    Sfx.Play(Sfx.ExtraLife);
                    roundBanner = true;
                }
            }
        }
        StartAttempt();
    }

    // ---------- The engine and the world ----------

    private void Exhaust()
    {
        if (!craft.Thrusting && !craft.Aborting) return;
        var (ux, uy) = craft.Up;
        var (nx, ny) = craft.ToWorld(0, 3.2f);
        var count = craft.Aborting ? 4 : 2;
        for (var i = 0; i < count; i++)
        {
            var spread = fx.Rand(-0.32f, 0.32f);
            var c = MathF.Cos(spread);
            var s = MathF.Sin(spread);
            var dx = -(ux * c - uy * s);
            var dy = -(ux * s + uy * c);
            var speed = fx.Rand(20, 34) * (craft.Aborting ? 1.3f : 1);
            var roll = random.Next(10);
            var color = roll < 2 ? Color.White : roll < 6 ? Flame1 : Flame2;
            fx.Add(Bit.Flame, nx, ny, craft.Vx + dx * speed, craft.Vy + dy * speed, color, 9 + random.Next(9));
        }
        // Where the jet meets the ground it throws up a sheet of dust, stronger the closer it is.
        for (var d = 2f; d < 30; d += 1)
        {
            var hx = nx - ux * d;
            var hy = ny - uy * d;
            var ground = moon.GroundAt(hx);
            if (hy < ground) continue;
            var power = 1 - d / 30;
            var n = (int)(power * (craft.Aborting ? 5 : 3) + fx.Rand(0, 1));
            for (var i = 0; i < n; i++)
            {
                var side = random.Next(2) * 2 - 1;
                fx.Add(Bit.Dust, Moon.Wrap(hx + side * fx.Rand(0, 1.5f)), ground - 0.4f, side * fx.Rand(8, 26) * (0.4f + power) - ux * 10, -fx.Rand(0.5f, 5) * power,
                    fx.DustColor, 18 + random.Next(28), 7);
            }
            break;
        }
    }

    private void UpdateVents()
    {
        foreach (var v in moon.Vents)
        {
            v.Timer--;
            if (v.Warning && tick % 6 == 0)
                fx.Add(Bit.Glow, v.X + fx.Rand(-1, 1), v.Y - 1, fx.Rand(-1, 1), -fx.Rand(3, 7), Color.FromArgb(120, 70, 60), 40, 0);
            if (v.Timer > 0) continue;
            v.Timer = 220 + random.Next(200) - moon.Round * 25;
            var bombs = 6 + moon.Round * 2;
            for (var i = 0; i < bombs; i++)
                fx.Add(Bit.Lava, v.X, v.Y - 1, fx.Rand(-10, 10), -fx.Rand(24, 40), i % 3 == 0 ? Gold : LavaHot, 600, 15, 1);
            for (var i = 0; i < 14; i++)
                fx.Add(Bit.Spark, v.X, v.Y - 1, fx.Rand(-12, 12), -fx.Rand(6, 30), i % 2 == 0 ? LavaHot : Flame1, 14 + random.Next(16), 20);
            fx.AddRing(v.X, v.Y - 1, 10, LavaHot, 40);
            if (Phase == LanderPhase.Flying) Sfx.Play(Sfx.SmallExplosion, 0.4f);
            if (MathF.Abs(Moon.Delta(cx, v.X)) < 40 / Math.Max(0.5f, scale)) shake = Math.Max(shake, 5);
        }
    }

    private static Color DustFor(MoonKind kind) => kind switch
    {
        MoonKind.Basin => Color.FromArgb(150, 150, 160),
        MoonKind.Ridge => Color.FromArgb(160, 146, 120),
        MoonKind.Frost => Color.FromArgb(200, 225, 255),
        MoonKind.Ember => Color.FromArgb(110, 92, 90),
        _ => Color.FromArgb(200, 120, 80),
    };

    /// <summary>One seat: their score, landers left and where they've got to.</summary>
    private sealed class Pilot
    {
        public Pilot(int id)
        {
            Id = id;
            Color = id == 0 ? P1Color : P2Color;
        }

        public int Id { get; }
        public Color Color { get; }
        public int Score, Shown, Ships = StartShips, MoonIndex, Landings, Perfects;

        // Input, latched between frames and used on the next tick.
        public bool Left, Right, Thrust, Abort, GreenWas, PendingSkip;
        public (bool Red, bool Green) LightsShown;
        public int LightsWrittenAt = -100;
    }
}
