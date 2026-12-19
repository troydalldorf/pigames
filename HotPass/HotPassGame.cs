using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;
using HotPass.Bits;

namespace HotPass;

public enum HotPassMode
{
    /// <summary>One player and a computer sous-chef in the other seat's place.</summary>
    Solo,
    /// <summary>Two cooks, one kitchen, shared coins.</summary>
    Coop,
    /// <summary>Stall War: mirrored half-kitchens and a shared ticket rail; the first to plate a ticket takes it.</summary>
    Versus,
}

/// <summary>
/// Hot Pass: an original co-op kitchen-chaos game. Tickets come down the rail; cooks fetch from
/// crates, chop on boards, boil and grill, put the parts on a plate and take it to the hatch before
/// the ticket runs out. Food left on the heat burns, and a burnt grill catches fire that spreads
/// until someone sprays it. Stick walks, Red grabs or drops, Green (held) chops or sprays, Blue
/// dashes, or with a raw ingredient held down throws it. A shift is three minutes, scored in coins
/// for up to three stars. Runs in fixed 60-a-second ticks timed by a clock.
/// </summary>
public partial class HotPassGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = Kitchen.Tps;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int CountTicks = 200, EndHold = 150, EndAuto = 900;

    public enum Phase { Pick, Count, Shift, End }

    private readonly HotPassMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Bot?[] bots = new Bot?[2];
    private readonly Seat[] seats = { new(), new() };
    private readonly ChefInput[] inputs = new ChefInput[2];
    private double lastMs = double.NaN, accumulatedMs;
    private readonly MusicLoop music = new();
    private int tick, phaseTicks, pick;
    private readonly int[] bestCoins;

    /// <param name="botSeats">Seats the computer plays at full speed, for tests and demos.</param>
    /// <param name="kitchen">Skip the picker and cook in this kitchen (an index into <see cref="Layouts.Shifts"/>).</param>
    public HotPassGame(HotPassMode mode = HotPassMode.Solo, Func<double>? clockMs = null, Random? random = null,
        bool[]? botSeats = null, int? kitchen = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        for (var i = 0; i < 2; i++)
            if (botSeats != null && i < botSeats.Length && botSeats[i]) bots[i] = new Bot(6, mode == HotPassMode.Versus ? 0 : i * 9, this.random.Next());
        if (mode == HotPassMode.Solo && bots[1] == null) bots[1] = new Bot(SousChefReact, 30, this.random.Next());
        bestCoins = Layouts.Shifts.Select(p => Best(Key(p))).ToArray();
        InitFx();
        if (mode == HotPassMode.Versus) StartCount(Layouts.War);
        else if (kitchen is { } k) StartCount(Layouts.Shifts[Math.Clamp(k, 0, Layouts.Shifts.Length - 1)]);
    }

    /// <summary>The sous-chef pauses this long at each station and walks at <see cref="SousChefSpeed"/> of full pace.</summary>
    public const int SousChefReact = 20;
    public const float SousChefSpeed = 0.85f;

    public Kitchen? Kitchen { get; private set; }
    public KitchenPlan Plan { get; private set; } = Layouts.Cart;
    public Phase Now { get; private set; } = Phase.Pick;
    public int Ticks => tick;
    public int Stars => Kitchen == null || mode == HotPassMode.Versus ? 0 : Plan.Stars(mode == HotPassMode.Coop).Count(v => Kitchen.Coins[0] >= v);

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => Key(Plan);
    public string HighScoreTitle => mode switch
    {
        HotPassMode.Versus => "STALL WAR",
        HotPassMode.Coop => Plan.Name + " 2P",
        _ => Plan.Name,
    };
    public int FinalScore => Kitchen == null ? 0 : mode == HotPassMode.Versus ? Kitchen.Coins.Max() : Kitchen.Coins[0];

    private string Key(KitchenPlan p) => mode switch
    {
        HotPassMode.Versus => "hotpass-war",
        HotPassMode.Coop => $"hotpass-{p.Key}-coop",
        _ => $"hotpass-{p.Key}-1p",
    };

    private static int Best(string key)
    {
        try
        {
            return HighScoreTable.Load(key).Entries.Select(e => e.Score).DefaultIfEmpty(0).Max();
        }
        catch
        {
            return 0;
        }
    }

    private bool Human(int id) => bots[id] == null && (id == 0 || mode != HotPassMode.Solo);

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(0, console);

    /// <summary>The far seat's stick is turned round, so pushing away from you moves away from you.</summary>
    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode != HotPassMode.Solo) Read(1, new PlayerConsoleInversionDecorator(console));
    }

    private void Read(int id, IPlayerConsole console)
    {
        var s = seats[id];
        var stick = console.ReadJoystick();
        var b = console.ReadButtons();
        s.In.Dx = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        s.In.Dy = stick.IsUp() ? -1 : stick.IsDown() ? 1 : 0;
        s.In.Red = b.IsRedPushed();
        s.In.Green = b.IsGreenPushed();
        s.In.Blue = b.IsBluePushed();
        if (s.In.Red) s.RedSeen = true;
        if (s.In.Green) s.GreenSeen = true;
        Lights(id, console);
    }

    private ChefInput Take(Seat s)
    {
        var i = s.In;
        i.Red |= s.RedSeen;
        i.Green |= s.GreenSeen;
        s.RedSeen = s.GreenSeen = false;
        return i;
    }

    private void Lights(int id, IPlayerConsole console)
    {
        var s = seats[id];
        (bool R, bool G, bool B) want;
        var blink = tick / 20 % 2 == 0;
        switch (Now)
        {
            case Phase.Pick:
                want = (false, id == 0 && blink, false);
                break;
            case Phase.Shift when Kitchen != null && id < Kitchen.Chefs.Length:
            {
                var c = Kitchen.Chefs[id];
                var work = c.Hold?.Kind == ItemKind.Extinguisher || (c.Hold == null && Kitchen.At(c.Faced.X, c.Faced.Y) is { Ch: 'B', Item: { Prep: Prep.Raw } it } && it.Choppable);
                want = (true, work, c.DashCd == 0);
                break;
            }
            case Phase.End:
                want = (false, phaseTicks > EndHold && blink, false);
                break;
            default:
                want = (false, false, false);
                break;
        }
        if (want == s.LightsShown && tick - s.LightsAt < TicksPerSecond / 2) return;
        console.LightButtons(red: want.R, green: want.G, blue: want.B, yellow: false);
        s.LightsShown = want;
        s.LightsAt = tick;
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
        PlayMusic();
    }

    /// <summary>Soft in the picker and the countdown, then faster as the shift runs out; silent for the results.</summary>
    private void PlayMusic()
    {
        if (Now == Phase.Shift && Kitchen is { Over: false } k) music.Play(HotPassMusic.Polka, HotPassMusic.Pace((double)k.Clock / Kitchen.Tps, k.Fires > 0));
        else if (Now is Phase.Pick or Phase.Count) music.Play(HotPassMusic.Polka, 0, 0.35f);
    }

    private void Tick()
    {
        tick++;
        phaseTicks++;
        StepFx();
        switch (Now)
        {
            case Phase.Pick:
                StepPick();
                break;
            case Phase.Count:
                Take(seats[0]);
                Take(seats[1]);
                if (phaseTicks % 50 == 0 && phaseTicks < CountTicks) Play(phaseTicks < 150 ? Sfx.Arcade.CountBeat : Sfx.Arcade.CountGo, 0.5f);
                if (phaseTicks >= CountTicks)
                {
                    Go(Phase.Shift);
                    Banner(mode == HotPassMode.Versus ? "RACE!" : "SERVICE!", 90);
                }
                break;
            case Phase.Shift:
            {
                var k = Kitchen!;
                for (var i = 0; i < k.Chefs.Length; i++)
                {
                    var human = Take(seats[i]);
                    inputs[i] = bots[i] is { } b ? b.Think(k, k.Chefs[i], bots[1 - i]) : Human(i) ? human : default;
                }
                k.Step(inputs.AsSpan(0, k.Chefs.Length));
                foreach (var e in k.Events) OnEvent(e);
                Ambience();
                if (k.Over) EndShift();
                break;
            }
            case Phase.End:
            {
                var press = false;
                for (var i = 0; i < 2; i++) press |= Take(seats[i]).Green;
                if (phaseTicks % 30 == 0 && phaseTicks < 120 && Stars > phaseTicks / 30 - 1) Play(Sfx.Coin, 0.5f, 1 + phaseTicks / 120f);
                if (State == GameOverState.None && ((press && phaseTicks > EndHold) || phaseTicks > EndAuto)) State = Outcome();
                break;
            }
        }
    }

    private GameOverState Outcome()
    {
        var k = Kitchen!;
        if (mode == HotPassMode.Versus)
            return k.Coins[0] > k.Coins[1] ? GameOverState.Player1Wins : k.Coins[1] > k.Coins[0] ? GameOverState.Player2Wins : GameOverState.Draw;
        if (Stars == 0) return GameOverState.EndOfGame;
        return mode == HotPassMode.Coop ? GameOverState.TeamWins : GameOverState.Player1Wins;
    }

    private void StepPick()
    {
        var i = Take(seats[0]);
        var s = seats[0];
        if (i.Dx != 0 && i.Dx != s.Was.Dx)
        {
            pick = (pick + i.Dx + Layouts.Shifts.Length) % Layouts.Shifts.Length;
            pickSlide = i.Dx * 12;
            Play(Sfx.Arcade.MenuMove, 0.4f);
        }
        var go = i.Green && !s.Was.Green && phaseTicks > 20;
        s.Was = i;
        if (go)
        {
            Play(Sfx.Select, 0.5f);
            StartCount(Layouts.Shifts[pick]);
        }
    }

    private void StartCount(KitchenPlan p)
    {
        Plan = p;
        Kitchen = new Kitchen(p, 2, mode == HotPassMode.Versus, random.Next());
        if (mode == HotPassMode.Solo && bots[1] != null && Kitchen.Chefs.Length > 1) Kitchen.Chefs[1].Speed = SousChefSpeed;
        Go(Phase.Count);
        ResetFx();
    }

    private void EndShift()
    {
        Go(Phase.End);
        Play(Sfx.Arcade.Over, 0.6f);
        if (Stars >= 2 || mode == HotPassMode.Versus) celebrate = 160;
    }

    private void Go(Phase p)
    {
        Now = p;
        phaseTicks = 0;
    }

    private sealed class Seat
    {
        public ChefInput In, Was;
        public bool RedSeen, GreenSeen;
        public (bool R, bool G, bool B) LightsShown = (true, true, true);
        public int LightsAt = -100;
    }
}
