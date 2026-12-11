using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Effects;
using Core.Scores;
using Tidecoil.Bits;

namespace Tidecoil;

public enum TidecoilMode
{
    /// <summary>Twelve stages over three depths, then round again faster; three bells (lives).</summary>
    Solo,
    /// <summary>Face to face: a spout in the middle feeds a chain toward each player's Maw. Best of three.</summary>
    Duel,
}

/// <summary>
/// Tidecoil: an original marble shooter. A chain of glowing sea pearls drifts along a reef channel
/// toward the Maw. Your diving bell slides along the seabed (the stick) and fires pearls straight up
/// (Green); Blue swaps the loaded pearl with the next. Three or more of a colour burst; if the two
/// sides of the gap match, the front of the chain is drawn back and can burst again for a combo.
/// Shots threaded through a gap to a row behind score a bonus. Blinking pearls are powers: Ebb pulls
/// the chain back, Flare bursts everything near it, Prism makes your next shot match any colour.
///
/// In the duel each player has a Maw of their own; your bursts surge the rival's chain toward theirs.
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public partial class TidecoilGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    public const int StartLives = 3;
    private const int ClearTicks = 180, SinkTicks = 150, RoundOverTicks = 210, BannerTicks = 120, HoldDelay = 8;
    public const float DuelSpeed = 0.045f, DuelRamp = 0.000015f;

    private enum Phase { Play, Clear, Sinking, RoundOver }

    private readonly TidecoilMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { new(), new() };
    private readonly int[] wins = new int[2];
    private double lastMs = double.NaN, accumulatedMs;
    private Phase phase;
    private int tick, phaseTicks, stageIndex, lives = StartLives, carried, round, shake, banner;
    private string bannerText = "";
    private int roundWinner = -1;

    public TidecoilGame(TidecoilMode mode = TidecoilMode.Solo, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        fireworks = new Fireworks(random: new Random(this.random.Next()));
        Board = NewBoard();
    }

    private bool Duel => mode == TidecoilMode.Duel;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "tidecoil-1p";
    public string HighScoreTitle => "TIDECOIL";
    /// <summary>The solo score. The duel has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => Duel ? 0 : Score;

    // Read-only views, for tests and tools.
    public Board Board { get; private set; }
    public int Score => carried + Board.Score[0];
    public int Ticks => tick;
    public int Lives => lives;
    public int StageNumber => stageIndex + 1;
    public int StagesCleared { get; private set; }
    public int Wins(int player) => wins[player];
    public bool Running => phase == Phase.Play;

    private Board NewBoard()
    {
        carried += Board?.Score[0] ?? 0;
        foreach (var s in seats) s.HoldTicks = 0;
        phase = Phase.Play;
        phaseTicks = 0;
        banner = BannerTicks;
        if (Duel)
        {
            round++;
            bannerText = $"ROUND {round}";
            var tracks = Stages.Duel();
            return new Board(true, tracks, new[] { int.MaxValue, int.MaxValue }, 4, DuelSpeed, new Random(random.Next())) { Ramp = DuelRamp };
        }
        var stage = Stages.Get(stageIndex);
        bannerText = $"{stage.Number} {stage.Depth}";
        return new Board(false, stage.Tracks, stage.Pearls, stage.Colours, stage.Speed, new Random(random.Next()));
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(0, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (Duel) Read(1, console);
    }

    private void Read(int id, IPlayerConsole console)
    {
        var s = seats[id];
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        // Player 2 sits across the box, so their right is the screen's left.
        var dir = stick.IsLeft() ? -1 : stick.IsRight() ? 1 : 0;
        s.Dir = id == 0 ? dir : -dir;
        var fire = buttons.IsGreenPushed();
        var swap = buttons.IsBluePushed();
        if (fire && !s.FireWas) s.PendingFire = true;
        if (swap && !s.SwapWas) s.PendingSwap = true;
        s.FireWas = fire;
        s.SwapWas = swap;

        // Green: ready to fire. Blue: the next pearl differs. Written only on change, or every half second.
        var bell = Board.Bells[id];
        var on = phase == Phase.Play;
        var lights = (Green: on && bell.Cool == 0, Blue: on && bell.Next != bell.Current && !bell.Prism);
        if (lights == s.LightsShown && tick - s.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: false, green: lights.Green, blue: lights.Blue, yellow: false);
        s.LightsShown = lights;
        s.LightsWrittenAt = tick;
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
        var inputs = new BellInput[Board.Bells.Length];
        for (var i = 0; i < inputs.Length; i++) inputs[i] = TakeInput(seats[i]);
        Board.Step(inputs, phase == Phase.Play);
        foreach (var e in Board.Events) OnEvent(e);
        StepFx();
        if (banner > 0) banner--;
        if (shake > 0) shake--;

        switch (phase)
        {
            case Phase.Play:
                if (Board.Swallowed >= 0) Swallowed(Board.Swallowed);
                else if (Board.Cleared) StageCleared();
                break;
            case Phase.Clear:
                if (++phaseTicks % 14 == 0) Celebrate(random.Next(8, 56), random.Next(8, 44));
                if (phaseTicks > ClearTicks)
                {
                    stageIndex++;
                    Board = NewBoard();
                }
                break;
            case Phase.Sinking:
                if (++phaseTicks > SinkTicks && Board.Sunk)
                {
                    if (lives > 0) Board = NewBoard();
                    else if (State == GameOverState.None) State = GameOverState.EndOfGame;
                }
                break;
            case Phase.RoundOver:
                if (++phaseTicks % 12 == 0) Celebrate(random.Next(8, 56), roundWinner == 0 ? random.Next(36, 56) : random.Next(8, 28));
                if (phaseTicks > RoundOverTicks)
                {
                    if (wins.Max() >= 2)
                    {
                        if (State == GameOverState.None) State = wins[0] > wins[1] ? GameOverState.Player1Wins : GameOverState.Player2Wins;
                    }
                    else Board = NewBoard();
                }
                break;
        }
    }

    /// <summary>
    /// A tap moves the bell exactly one pixel, so lining up a column is easy; held past
    /// <see cref="HoldDelay"/> ticks it glides, speeding up to cross the screen in about a second.
    /// </summary>
    private static BellInput TakeInput(Seat s)
    {
        var input = new BellInput { Fire = s.PendingFire, Swap = s.PendingSwap };
        s.PendingFire = s.PendingSwap = false;
        if (s.Dir == 0)
        {
            s.HoldTicks = 0;
            return input;
        }
        if (s.HoldTicks == 0) input.Dx = s.Dir;
        else if (s.HoldTicks >= HoldDelay) input.Dx = s.Dir * Math.Min(1.1f, 0.35f + (s.HoldTicks - HoldDelay) * 0.04f);
        s.HoldTicks++;
        return input;
    }

    private void Swallowed(int chain)
    {
        shake = 16;
        if (!Duel)
        {
            lives--;
            Board.Sink();
            phase = Phase.Sinking;
            phaseTicks = 0;
            bannerText = lives > 0 ? "THE MAW" : "LAST BELL";
            banner = SinkTicks;
            return;
        }
        roundWinner = 1 - chain;
        wins[roundWinner]++;
        Board.Chains[chain].Sinking = true;
        phase = Phase.RoundOver;
        phaseTicks = 0;
    }

    private void StageCleared()
    {
        StagesCleared++;
        var furthest = Board.Chains.Max(c => c.Furthest);
        var bonus = (int)((1 - furthest) * 100) * 10;
        carried += bonus;
        phase = Phase.Clear;
        phaseTicks = 0;
        bannerText = bonus > 0 ? $"CLEAR +{bonus}" : "CLEAR";
        banner = ClearTicks;
        Celebrate(32, 26);
    }

    private class Seat
    {
        public int Dir, HoldTicks;
        public bool PendingFire, PendingSwap, FireWas, SwapWas;
        public (bool Green, bool Blue) LightsShown;
        public int LightsWrittenAt = -100;
    }
}
