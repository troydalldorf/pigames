using System.Diagnostics;
using Core;
using Core.Scores;
using Core.Sounds;
using Shatterbelt.Bits;

namespace Shatterbelt;

public enum ShatterbeltMode
{
    /// <summary>A sector run: three ships, an extra one every 10,000.</summary>
    Solo,
    /// <summary>Two ships, five shared lives; fly through your partner's beacon to bring them back.</summary>
    Coop,
    /// <summary>Rock Fight: shots hit the rival, first to five kills.</summary>
    Duel,
}

/// <summary>
/// Shatterbelt: an original rock-shooter for the 64×64 panel. Turn with the stick, thrust with up,
/// Green fires (four shots in flight), Blue blinks a short hop forward, Red fires the breaker
/// shockwave once twelve ore are scooped. Rocks are stone, ice, iron, volatile or crystal, each
/// with its own behaviour, and every fourth sector changes the rules: a volatile field, a mother
/// rock, a gravity well, an eclipse. Runs in fixed 60-per-second ticks timed by a clock.
/// </summary>
public partial class ShatterbeltGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int BannerTicks = 150, ClearTicks = 170, EndTicks = 150;

    private enum Phase { Play, Clear, Ending }

    private readonly ShatterbeltMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { new(), new() };
    private double lastMs = double.NaN, accumulatedMs;
    private Phase phase;
    private int tick, phaseTicks, banner, freeze, clearBonus;

    public ShatterbeltGame(ShatterbeltMode mode = ShatterbeltMode.Solo, Func<double>? clockMs = null, Random? random = null)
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
        Field = new Field(mode switch { ShatterbeltMode.Coop => FieldMode.Coop, ShatterbeltMode.Duel => FieldMode.Duel, _ => FieldMode.Solo }, new Random(this.random.Next()));
        for (var i = 0; i < stars.Length; i++) stars[i] = (this.random.Next(64), this.random.Next(64), 0.2f + (float)this.random.NextDouble() * 0.6f);
        StartSector(1);
    }

    private bool Duel => mode == ShatterbeltMode.Duel;
    private bool TwoShips => mode != ShatterbeltMode.Solo;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => mode == ShatterbeltMode.Coop ? "shatterbelt-coop" : "shatterbelt-1p";
    public string HighScoreTitle => mode == ShatterbeltMode.Coop ? "SHATTERBELT 2P" : "SHATTERBELT";
    /// <summary>The solo or team score. The duel has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => Duel ? 0 : Field.TeamScore;

    // Read-only views, for tests and tools.
    public Field Field { get; }
    public int Ticks => tick;
    public int SectorNumber => Field.Sector.Number;
    public int SectorsCleared { get; private set; }
    public bool Running => phase == Phase.Play;

    private void StartSector(int number)
    {
        Field.Load(Sector.Get(number));
        phase = Phase.Play;
        phaseTicks = 0;
        banner = Duel ? 90 : BannerTicks;
        if (number > 1) Sfx.Play(Sfx.LevelUp, 0.7f);
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(0, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (TwoShips) Read(1, console);
    }

    private void Read(int id, IPlayerConsole console)
    {
        var s = seats[id];
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        // Turning is the same either side of the box: clockwise from above is clockwise for both.
        s.Turn = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        s.Thrust = stick.IsUp();
        var green = buttons.IsGreenPushed();
        var blue = buttons.IsBluePushed();
        var red = buttons.IsRedPushed();
        s.Fire = green;
        if (green && !s.GreenWas) s.PendingFire = true;
        if (blue && !s.BlueWas) s.PendingBlink = true;
        if (red && !s.RedWas) s.PendingBreaker = true;
        s.GreenWas = green;
        s.BlueWas = blue;
        s.RedWas = red;

        // Green: a shot is free. Blue: blink is ready. Red: the breaker is charged (it pulses).
        var ship = Field.Ships[id];
        var live = phase != Phase.Ending && ship.Alive;
        var lights = (Red: live && ship.BreakerReady && tick / 15 % 2 == 0,
            Green: live && Field.ShotsInFlight(id) < Field.MaxShots,
            Blue: live && ship.BlinkCool == 0);
        if (lights == s.LightsShown && tick - s.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: false);
        s.LightsShown = lights;
        s.LightsWrittenAt = tick;
    }

    private ShipInput TakeInput(Seat s)
    {
        var input = new ShipInput
        {
            Turn = s.Turn, Thrust = s.Thrust, Fire = s.Fire,
            FirePressed = s.PendingFire, Blink = s.PendingBlink, Breaker = s.PendingBreaker,
        };
        s.PendingFire = s.PendingBlink = s.PendingBreaker = false;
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

    private void Tick()
    {
        tick++;
        StepFx();
        if (banner > 0) banner--;
        // Hit-stop: a big break holds the action for a couple of ticks.
        if (freeze > 0)
        {
            freeze--;
            return;
        }

        var inputs = new ShipInput[Field.Ships.Length];
        for (var i = 0; i < inputs.Length; i++) inputs[i] = phase == Phase.Ending ? default : TakeInput(seats[i]);
        Field.Step(inputs);
        foreach (var e in Field.Events) OnEvent(e);
        foreach (var ship in Field.Ships)
            if (ship.Alive && ship.Thrusting && tick % 10 == 0)
                Sfx.PlayVaried(Sfx.Thrust, 0.35f);

        switch (phase)
        {
            case Phase.Play:
                if (Field.Over) EndGame();
                else if (Field.Cleared) SectorCleared();
                break;
            case Phase.Clear:
                if (++phaseTicks % 20 == 0 && phaseTicks < ClearTicks - 40) Celebrate();
                if (Field.Over) EndGame();
                else if (phaseTicks > ClearTicks) StartSector(Field.Sector.Number + 1);
                break;
            case Phase.Ending:
                if (++phaseTicks > EndTicks && State == GameOverState.None)
                {
                    if (!Duel) State = GameOverState.EndOfGame;
                    else
                    {
                        var (a, b) = (Field.Ships[0].Kills, Field.Ships[1].Kills);
                        State = a == b ? GameOverState.Draw : a > b ? GameOverState.Player1Wins : GameOverState.Player2Wins;
                    }
                }
                break;
        }
    }

    private void SectorCleared()
    {
        SectorsCleared++;
        clearBonus = 250 + 50 * Field.Sector.Number;
        var living = Field.Ships.Where(s => !s.Out).ToList();
        foreach (var s in living) s.Score += clearBonus / living.Count;
        phase = Phase.Clear;
        phaseTicks = 0;
        Sfx.Play(Sfx.BigClear, 0.8f);
        Celebrate();
    }

    private void EndGame()
    {
        phase = Phase.Ending;
        phaseTicks = 0;
        if (Duel)
        {
            var winner = Field.Ships[0].Kills >= Field.DuelTarget ? 0 : 1;
            for (var i = 0; i < 4; i++) Celebrate(winner == 0 ? 44 : 20);
        }
    }

    private sealed class Seat
    {
        public int Turn;
        public bool Thrust, Fire, PendingFire, PendingBlink, PendingBreaker, GreenWas, BlueWas, RedWas;
        public (bool Red, bool Green, bool Blue) LightsShown;
        public int LightsWrittenAt = -100;
    }
}
