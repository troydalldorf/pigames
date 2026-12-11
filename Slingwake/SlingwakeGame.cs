using System.Diagnostics;
using Core;
using Core.Scores;
using Core.Sounds;
using Slingwake.Bits;

namespace Slingwake;

public enum SlingwakeMode
{
    /// <summary>The sector run: three ships, an extra one every 15,000.</summary>
    Solo,
    /// <summary>Two ships, five shared lives, escape pods to reel in.</summary>
    Coop,
    /// <summary>Two players pick Duel, Tug or Hot Mine.</summary>
    Versus,
    /// <summary>Shred Trials: six short rooms against par times, one life each.</summary>
    Trials,
}

/// <summary>
/// Slingwake: an original grapple-and-fling space shooter for the 64×64 panel. Turn with the stick,
/// thrust with up, reel in with down. Green fires (or, while holding something, lashes it to a second
/// thing). Hold Blue to hook whatever's ahead and swing it; let go to throw it. Red is the overload,
/// once ten scrap are in. The arena's walls are charged: anything that hits them fast is shredded.
/// Runs in fixed 60-per-second ticks timed by a clock.
/// </summary>
public partial class SlingwakeGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int BannerTicks = 150, ClearTicks = 170, EndTicks = 180, PickTicks = 900;

    private enum Phase { Pick, Play, Clear, Upgrade, Ending }

    private static readonly (string Name, ArenaMode Mode)[] Variants =
    {
        ("DUEL", ArenaMode.Duel), ("TUG", ArenaMode.Tug), ("HOT MINE", ArenaMode.HotMine),
    };

    private readonly SlingwakeMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { new(), new() };
    private double lastMs = double.NaN, accumulatedMs;
    private Phase phase;
    private int tick, phaseTicks, banner, freeze, clearBonus, pickCursor;
    private int trialIndex, trialTicks, trialTotal;
    private readonly List<int> trialScores = new();

    public SlingwakeGame(SlingwakeMode mode = SlingwakeMode.Solo, Func<double>? clockMs = null, Random? random = null)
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
        for (var i = 0; i < stars.Length; i++) stars[i] = (this.random.Next(2, 62), this.random.Next(2, 62), 0.2f + (float)this.random.NextDouble() * 0.6f);
        switch (mode)
        {
            case SlingwakeMode.Versus:
                Arena = new Arena(ArenaMode.Duel, new Random(this.random.Next()));
                Arena.LoadVersus();
                phase = Phase.Pick;
                break;
            case SlingwakeMode.Trials:
                Arena = new Arena(ArenaMode.Trial, new Random(this.random.Next()));
                StartTrial(0);
                break;
            default:
                Arena = new Arena(mode == SlingwakeMode.Coop ? ArenaMode.Coop : ArenaMode.Solo, new Random(this.random.Next()));
                StartSector(1);
                break;
        }
    }

    private bool Versus => mode == SlingwakeMode.Versus;
    private bool TwoShips => mode is SlingwakeMode.Coop or SlingwakeMode.Versus;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => mode switch { SlingwakeMode.Coop => "slingwake-coop", SlingwakeMode.Trials => "slingwake-trials", _ => "slingwake-1p" };
    public string HighScoreTitle => mode switch { SlingwakeMode.Coop => "SLINGWAKE 2P", SlingwakeMode.Trials => "SHRED TRIALS", _ => "SLINGWAKE" };
    /// <summary>The run's score, or the trials' total. Versus has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => mode switch { SlingwakeMode.Versus => 0, SlingwakeMode.Trials => trialTotal, _ => Arena.TeamScore };

    // Read-only views, for tests and tools.
    public Arena Arena { get; private set; }
    public int Ticks => tick;
    public int SectorNumber => Arena.Sector.Number;
    public int SectorsCleared { get; private set; }
    public bool Running => phase == Phase.Play;
    public bool Picking => phase is Phase.Pick or Phase.Upgrade;
    public bool ChoosingVariant => phase == Phase.Pick;
    public IReadOnlyList<int> TrialScores => trialScores;
    public ArenaMode Variant => Arena.Mode;

    private void StartSector(int number)
    {
        Arena.Load(Sector.Get(number));
        phase = Phase.Play;
        phaseTicks = 0;
        banner = BannerTicks;
        if (number > 1) Sfx.Play(Sfx.LevelUp, 0.7f);
    }

    private void StartTrial(int index)
    {
        trialIndex = index;
        trialTicks = 0;
        foreach (var s in Arena.Ships)
        {
            s.Out = false;
            s.Lives = 1;
            s.Dead = 0;
            s.Pod = 0;
        }
        Arena.Load(Trial.All[index]);
        phase = Phase.Play;
        phaseTicks = 0;
        banner = BannerTicks;
        if (index > 0) Sfx.Play(Sfx.LevelUp, 0.6f);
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
        s.Turn = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        s.Thrust = stick.IsUp();
        s.Reel = stick.IsDown();
        var green = buttons.IsGreenPushed();
        var blue = buttons.IsBluePushed();
        var red = buttons.IsRedPushed();
        s.Fire = green;
        s.Hook = blue;
        if (green && !s.GreenWas) s.PendingGreen = true;
        if (blue && !s.BlueWas) s.PendingBlue = true;
        if (red && !s.RedWas) s.PendingRed = true;
        var vertical = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        if (vertical != 0 && vertical != s.StickWas) s.PendingMove = vertical;
        s.StickWas = vertical;
        s.GreenWas = green;
        s.BlueWas = blue;
        s.RedWas = red;
        Light(id, console);
    }

    private void Light(int id, IPlayerConsole console)
    {
        var s = seats[id];
        (bool Red, bool Green, bool Blue) lights;
        if (Picking) lights = (false, true, false);
        else if (id >= Arena.Ships.Length || phase == Phase.Ending) lights = (false, false, false);
        else
        {
            var ship = Arena.Ships[id];
            var live = ship.Alive;
            var rope = Arena.TetherOf(ship);
            // Blue says what the rope is doing: steady while you hold something, a fast flicker once
            // a throw would kill, off while a hook is in flight or a cut is under way.
            var blueOn = live && (rope == null ? Arena.HookOf(ship) == null && ship.Cut == 0 : !rope.Hot || tick / 4 % 2 == 0);
            var greenOn = live && (rope?.B is Thing || Arena.GunOn && Arena.ShotsInFlight(id) < ship.MaxShots);
            lights = (live && ship.OverloadReady && tick / 15 % 2 == 0, greenOn, blueOn);
        }
        if (lights == s.LightsShown && tick - s.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: false);
        s.LightsShown = lights;
        s.LightsWrittenAt = tick;
    }

    private ShipInput TakeInput(Seat s)
    {
        var input = new ShipInput
        {
            Turn = s.Turn, Thrust = s.Thrust, Reel = s.Reel, Fire = s.Fire, FirePressed = s.PendingGreen,
            Overload = s.PendingRed,
            // A tap shorter than a tick still counts as a press.
            Hook = s.Hook || s.PendingBlue,
        };
        s.PendingGreen = s.PendingRed = s.PendingBlue = false;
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
        switch (phase)
        {
            case Phase.Pick:
                StepPick();
                return;
            case Phase.Upgrade:
                StepUpgrade();
                return;
        }
        if (freeze > 0)
        {
            freeze--;
            return;
        }

        var inputs = new ShipInput[Arena.Ships.Length];
        for (var i = 0; i < inputs.Length; i++) inputs[i] = phase == Phase.Ending ? default : TakeInput(seats[i]);
        Arena.Step(inputs);
        foreach (var e in Arena.Events) OnEvent(e);
        foreach (var ship in Arena.Ships)
            if (ship.Alive && ship.Thrusting && tick % 10 == 0)
                Sfx.PlayVaried(Sfx.Thrust, 0.3f);

        switch (phase)
        {
            case Phase.Play:
                if (mode == SlingwakeMode.Trials) StepTrial();
                else if (Arena.Over) EndGame();
                else if (Arena.Cleared) SectorCleared();
                break;
            case Phase.Clear:
                if (++phaseTicks % 20 == 0 && phaseTicks < ClearTicks - 40 && clearBonus > 0) Celebrate();
                if (mode == SlingwakeMode.Trials)
                {
                    if (phaseTicks > ClearTicks)
                    {
                        if (trialIndex + 1 < Trial.All.Length) StartTrial(trialIndex + 1);
                        else EndGame();
                    }
                    break;
                }
                if (Arena.Over) EndGame();
                else if (phaseTicks > ClearTicks)
                {
                    if (Arena.Sector.UpgradeAfter && OfferUpgrades()) break;
                    StartSector(Arena.Sector.Number + 1);
                }
                break;
            case Phase.Ending:
                if (++phaseTicks > EndTicks && State == GameOverState.None)
                {
                    if (!Versus) State = GameOverState.EndOfGame;
                    else
                    {
                        var (a, b) = (Arena.Ships[0].Kills, Arena.Ships[1].Kills);
                        State = a == b ? GameOverState.Draw : a > b ? GameOverState.Player1Wins : GameOverState.Player2Wins;
                    }
                }
                break;
        }
    }

    private void SectorCleared()
    {
        SectorsCleared++;
        clearBonus = 500 + 100 * Arena.Sector.Number;
        var living = Arena.Ships.Where(s => !s.Out).ToList();
        foreach (var s in living) s.Score += clearBonus / living.Count;
        phase = Phase.Clear;
        phaseTicks = 0;
        Sfx.Play(Sfx.BigClear, 0.8f);
        Celebrate();
    }

    private void StepTrial()
    {
        trialTicks++;
        var ship = Arena.Ships[0];
        var failed = ship.Out || trialTicks > Trial.TimeLimitSeconds * TicksPerSecond;
        if (!failed && !Arena.Cleared) return;
        var t = Trial.All[trialIndex];
        if (failed) clearBonus = 0;
        else
        {
            var spare = Math.Max(0, t.ParSeconds * TicksPerSecond - trialTicks);
            clearBonus = 1000 + spare * 40 / TicksPerSecond;
        }
        trialScores.Add(clearBonus);
        trialTotal += clearBonus;
        phase = Phase.Clear;
        phaseTicks = 0;
        if (failed) Sfx.Play(Sfx.Miss, 0.7f);
        else
        {
            Sfx.Play(Sfx.BigClear, 0.8f);
            Celebrate();
        }
    }

    private void EndGame()
    {
        phase = Phase.Ending;
        phaseTicks = 0;
        if (Versus)
        {
            var winner = Arena.Ships[0].Kills > Arena.Ships[1].Kills ? 0 : 1;
            for (var i = 0; i < 4; i++) Celebrate(winner == 0 ? 44 : 20);
        }
    }

    // ---------- The versus picker ----------

    private void StepPick()
    {
        phaseTicks++;
        foreach (var s in seats)
        {
            if (s.PendingMove != 0)
            {
                pickCursor = (pickCursor + s.PendingMove + Variants.Length) % Variants.Length;
                Sfx.Play(Sfx.Tick, 0.4f);
            }
            s.PendingMove = 0;
        }
        var go = seats.Any(s => s.PendingGreen) || phaseTicks > PickTicks;
        foreach (var s in seats) s.PendingGreen = s.PendingBlue = s.PendingRed = false;
        if (!go) return;
        Sfx.Play(Sfx.Select, 0.6f);
        Arena = new Arena(Variants[pickCursor].Mode, new Random(random.Next()));
        Arena.LoadVersus();
        phase = Phase.Play;
        phaseTicks = 0;
        banner = 100;
    }

    /// <summary>The variant the picker is on; for the sim, which drives it through the controllers.</summary>
    public int PickCursor => pickCursor;

    // ---------- Upgrades between nebulae ----------

    private readonly List<Upgrade>[] offers = { new(), new() };
    private readonly int[] upgradeCursor = new int[2];
    private readonly bool[] picked = new bool[2];

    public IReadOnlyList<Upgrade> Offer(int id) => offers[id];

    private bool OfferUpgrades()
    {
        var any = false;
        for (var i = 0; i < Arena.Ships.Length; i++)
        {
            var s = Arena.Ships[i];
            offers[i].Clear();
            picked[i] = true;
            upgradeCursor[i] = 0;
            if (s.Out) continue;
            var left = Enum.GetValues<Upgrade>().Where(u => !s.Upgrades.Contains(u)).OrderBy(_ => random.Next()).Take(3).ToList();
            if (left.Count == 0) continue;
            offers[i].AddRange(left);
            picked[i] = false;
            any = true;
        }
        if (!any) return false;
        phase = Phase.Upgrade;
        phaseTicks = 0;
        Sfx.Play(Sfx.Bonus, 0.6f);
        return true;
    }

    private void StepUpgrade()
    {
        phaseTicks++;
        for (var i = 0; i < Arena.Ships.Length; i++)
        {
            var s = seats[i];
            if (picked[i])
            {
                s.PendingMove = 0;
                s.PendingGreen = false;
                continue;
            }
            if (s.PendingMove != 0)
            {
                upgradeCursor[i] = (upgradeCursor[i] + s.PendingMove + offers[i].Count) % offers[i].Count;
                Sfx.Play(Sfx.Tick, 0.4f);
            }
            s.PendingMove = 0;
            if (s.PendingGreen || phaseTicks > PickTicks) Take(i, offers[i][upgradeCursor[i]]);
            s.PendingGreen = s.PendingBlue = s.PendingRed = false;
        }
        if (picked.Take(Arena.Ships.Length).All(p => p)) StartSector(Arena.Sector.Number + 1);
    }

    private void Take(int id, Upgrade u)
    {
        var s = Arena.Ships[id];
        s.Upgrades.Add(u);
        if (u == Upgrade.ShieldPlus)
        {
            s.ShieldMax = 2;
            s.Shield = 2;
        }
        picked[id] = true;
        Sfx.Play(Sfx.PowerUp, 0.5f);
    }

    public static string UpgradeName(Upgrade u) => u switch
    {
        Upgrade.LongRope => "ROPE+",
        Upgrade.FastReel => "REEL+",
        Upgrade.Magnet => "MAGNET",
        Upgrade.ShieldPlus => "SHIELD+",
        _ => "GUN+",
    };

    private sealed class Seat
    {
        public int Turn, PendingMove, StickWas;
        public bool Thrust, Reel, Fire, Hook, PendingGreen, PendingBlue, PendingRed, GreenWas, BlueWas, RedWas;
        public (bool Red, bool Green, bool Blue) LightsShown;
        public int LightsWrittenAt = -100;
    }
}
