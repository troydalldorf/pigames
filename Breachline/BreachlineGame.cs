using System.Diagnostics;
using Core;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;
using Breachline.Bits;

namespace Breachline;

public enum BreachlineMode
{
    /// <summary>The four-sector run alone: half the enemies, a self-aiming turret, no revives.</summary>
    Solo,
    /// <summary>The run for two: a shared camera, revives, and a half-track with a driver and a gunner.</summary>
    Coop,
    /// <summary>Firefight: versus in a fixed arena that's the same from both seats; first to five kills.</summary>
    Firefight,
}

/// <summary>
/// Breachline: an original top-down commando game. The map scrolls sideways across the table, so
/// neither seat plays upside down. Stick moves (you face where you move), Red fires (hold it to
/// strafe), Green throws a grenade, Blue boards or leaves the half-track and fires flares at night.
/// Four sectors: Green Ford, Fuel Yard, Night Gorge and Iron Gate. Runs in fixed 60-per-second
/// ticks timed by a clock.
/// </summary>
public partial class BreachlineGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int BannerTicks = 170, ClearTicks = 240, EndTicks = 200;

    private enum Phase { Play, Clear, Ending }

    private readonly BreachlineMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { new(), new() };
    private double lastMs = double.NaN, accumulatedMs;
    private Phase phase;
    private int tick, phaseTicks, banner, clearBonus;

    public BreachlineGame(BreachlineMode mode = BreachlineMode.Solo, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        fireworks = new Core.Effects.Fireworks(random: new Random(this.random.Next()));
        Field = new Field(mode switch { BreachlineMode.Coop => FieldMode.Coop, BreachlineMode.Firefight => FieldMode.Versus, _ => FieldMode.Solo }, new Random(this.random.Next()));
        if (mode == BreachlineMode.Firefight) Field.LoadArena(this.random.Next(Bits.Field.ArenaNames.Length));
        else Field.LoadSector(0);
        banner = BannerTicks;
    }

    private bool Versus => mode == BreachlineMode.Firefight;
    private bool TwoSeats => mode != BreachlineMode.Solo;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => mode == BreachlineMode.Coop ? "breachline-coop" : "breachline-1p";
    public string HighScoreTitle => mode == BreachlineMode.Coop ? "BREACHLINE 2P" : "BREACHLINE";
    /// <summary>The solo or team score. Firefight has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => Versus ? 0 : Field.TeamScore;

    // Read-only views, for tests and tools.
    public Field Field { get; }
    public int Ticks => tick;
    public int SectorIndex => Field.Sector?.Index ?? -1;
    public int SectorsCleared { get; private set; }
    public bool Running => phase == Phase.Play;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(0, console);

    /// <summary>The far seat's stick is turned round, so pushing away from you moves you away from you.</summary>
    public void Handle2PInput(IPlayerConsole console)
    {
        if (TwoSeats) Read(1, new PlayerConsoleInversionDecorator(console));
    }

    private void Read(int id, IPlayerConsole console)
    {
        var s = seats[id];
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        s.Dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        s.Dy = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        var red = buttons.IsRedPushed();
        var green = buttons.IsGreenPushed();
        var blue = buttons.IsBluePushed();
        s.Fire = red;
        if (green && !s.GreenWas) s.PendingGrenade = true;
        if (blue && !s.BlueWas) s.PendingAction = true;
        s.GreenWas = green;
        s.BlueWas = blue;

        // Red: you can shoot. Green: a grenade is ready. Blue: the half-track is in reach, or a flare is ready.
        var me = Field.Soldiers[id];
        var live = phase == Phase.Play && me.Standing;
        var v = Field.Vehicle;
        var nearTrack = v != null && !v.Dead && v.Burn == 0 && (me.Riding == v || (MathF.Abs(v.X - me.X) < 8 && MathF.Abs(v.Y - me.Y) < 7 && (v.Driver < 0 || v.Gunner < 0)));
        var lights = (Red: live, Green: live && me.Riding == null && me.Grenades > 0 && me.GrenadeCool == 0,
            Blue: live && (nearTrack ? tick / 12 % 2 == 0 : Field.Night && me.FlareCool == 0 && me.Riding == null));
        if (lights == s.LightsShown && tick - s.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: false);
        s.LightsShown = lights;
        s.LightsWrittenAt = tick;
    }

    private SoldierInput TakeInput(Seat s)
    {
        var input = new SoldierInput { Dx = s.Dx, Dy = s.Dy, Fire = s.Fire, Grenade = s.PendingGrenade, Action = s.PendingAction };
        s.PendingGrenade = s.PendingAction = false;
        return input;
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
        for (var i = 0; i < Math.Min(ticks, 8); i++) Tick();
    }

    private readonly SoldierInput[] inputs = new SoldierInput[2];

    private void Tick()
    {
        tick++;
        StepFx();
        if (banner > 0) banner--;

        if (phase == Phase.Play)
        {
            for (var i = 0; i < Field.Soldiers.Length; i++) inputs[i] = TakeInput(seats[i]);
            Field.Step(inputs.AsSpan(0, Field.Soldiers.Length));
            foreach (var e in Field.Events) OnEvent(e);
            Ambience();
            if (Field.Over || Field.Won) EndGame();
            else if (Field.SectorDone) SectorCleared();
            return;
        }

        phaseTicks++;
        if (phase == Phase.Clear)
        {
            if (phaseTicks == 60 || phaseTicks == 110) Celebrate();
            if (phaseTicks > ClearTicks)
            {
                Field.LoadSector(Field.Sector!.Index + 1);
                phase = Phase.Play;
                banner = BannerTicks;
                Play(Sfx.LevelUp, 0.6f);
            }
            return;
        }

        if (Field.Won && phaseTicks % 25 == 0 && phaseTicks < EndTicks - 30) Celebrate();
        if (phaseTicks <= EndTicks || State != GameOverState.None) return;
        if (Versus)
        {
            var (a, b) = (Field.Soldiers[0].Kills, Field.Soldiers[1].Kills);
            State = a == b ? GameOverState.Draw : a > b ? GameOverState.Player1Wins : GameOverState.Player2Wins;
        }
        else if (Field.Won) State = mode == BreachlineMode.Coop ? GameOverState.TeamWins : GameOverState.Player1Wins;
        else State = GameOverState.EndOfGame;
    }

    private void SectorCleared()
    {
        SectorsCleared++;
        var seconds = Field.SectorTicks / TicksPerSecond;
        clearBonus = 2000 + Math.Max(0, 180 - seconds) * 10;
        var standing = Field.Soldiers.Where(s => !s.Out).ToList();
        foreach (var s in standing) s.Score += clearBonus / standing.Count;
        phase = Phase.Clear;
        phaseTicks = 0;
        Play(Sfx.BigClear, 0.7f);
        Celebrate();
    }

    private void EndGame()
    {
        phase = Phase.Ending;
        phaseTicks = 0;
        if (Field.Won)
        {
            clearBonus = 2000 + Field.Soldiers.Sum(s => s.Out ? 0 : s.Lives) * 5000;
            var standing = Field.Soldiers.Where(s => !s.Out).ToList();
            foreach (var s in standing) s.Score += clearBonus / Math.Max(1, standing.Count);
            Play(Sfx.Bonus, 0.7f);
            Celebrate();
        }
        else if (Versus)
        {
            var winner = Field.Soldiers[0].Kills >= Bits.Field.VersusTarget ? 0 : 1;
            for (var i = 0; i < 3; i++) Celebrate(winner == 0 ? 44 : 20);
            Play(Sfx.Bonus, 0.6f);
        }
        else Play(Sfx.PowerDown, 0.6f);
    }

    private sealed class Seat
    {
        public int Dx, Dy;
        public bool Fire, PendingGrenade, PendingAction, GreenWas, BlueWas;
        public (bool Red, bool Green, bool Blue) LightsShown;
        public int LightsWrittenAt = -100;
    }
}
