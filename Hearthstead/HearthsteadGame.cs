using System.Diagnostics;
using Core;
using Core.Scores;
using Core.Sounds;
using Hearthstead.Bits;

namespace Hearthstead;

public enum HearthsteadMode
{
    /// <summary>Gold Rush, Paintball, Hide and Seek or the Mix, against the computer.</summary>
    Solo,
    /// <summary>The same against a second player, each with half the panel facing their seat.</summary>
    Versus,
    /// <summary>Night Raid alone, with a high-score table.</summary>
    Raid,
    /// <summary>Night Raid together.</summary>
    RaidTogether,
}

public enum HearthsteadPhase { Title, Playing, Results, Crown }

/// <summary>
/// Hearthstead: four quick games on one floating block island that you can dig, build on and fall right
/// through, because gravity turns over at its core and there's a second world underneath.
///
/// Stick walks and turns. Green digs, hits or shoots. Red jumps. Blue uses the item in hand; held, the
/// stick looks up and down or swaps item. (Yellow is the arcade's pause.)
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public partial class HearthsteadGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60, MixRounds = 5, CrownsToWin = 3;
    private const double TickMs = 1000.0 / TicksPerSecond;

    /// <summary>What the title screen offers; null is the Mix.</summary>
    public static readonly (GameKind? Kind, string Name)[] Choices =
        { (null, "MIX"), (GameKind.GoldRush, "GOLD RUSH"), (GameKind.Paintball, "PAINTBALL"), (GameKind.HideAndSeek, "HIDE AND SEEK") };

    private readonly HearthsteadMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Seat[] seats = { new(), new() };
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, phaseTicks;
    private Round? backdrop;

    private sealed class Seat
    {
        public Pad Pad;
        public Buttons Pressed, LastButtons;
        public JoystickDirection Pushed, LastStick;
        public (bool R, bool G, bool B, bool Y) LightsShown;
        public int LightsWrittenAt = -999;
    }

    public HearthsteadGame() : this(HearthsteadMode.Solo) { }

    public HearthsteadGame(HearthsteadMode mode, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        if (Raid) Begin(GameKind.NightRaid);
        else backdrop = new Round(GameKind.GoldRush, 1, this.random);
    }

    public HearthsteadMode Mode => mode;
    public int Humans => mode is HearthsteadMode.Versus or HearthsteadMode.RaidTogether ? 2 : 1;
    private bool Raid => mode is HearthsteadMode.Raid or HearthsteadMode.RaidTogether;
    public HearthsteadPhase Phase { get; private set; } = HearthsteadPhase.Title;
    public Round? Round { get; private set; }
    public int Choice { get; private set; }
    public bool Mixing { get; private set; }
    public int RoundsPlayed { get; private set; }
    public int[] Crowns { get; } = new int[2];

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => mode == HearthsteadMode.RaidTogether ? "hearthstead-raid-coop" : "hearthstead-raid-1p";
    public string HighScoreTitle => "NIGHT RAID";
    /// <summary>Night Raid's score; the contests don't keep a table.</summary>
    public int FinalScore => Raid ? Round?.RaidScore ?? 0 : 0;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(0, console);

    // Player 2's half of the panel is turned round to face them, so their stick needs no turning.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (Humans == 2) Read(1, console);
    }

    private void Read(int seat, IPlayerConsole console)
    {
        var s = seats[seat];
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        s.Pressed |= buttons & ~s.LastButtons;
        s.Pushed |= stick & ~s.LastStick;
        (s.LastButtons, s.LastStick) = (buttons, stick);
        s.Pad = Pad.From(stick, buttons);

        // Written only when they change (each write is a slow I2C transfer), or every half second.
        var lights = Lights(seat);
        if (lights == s.LightsShown && tick - s.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.R, green: lights.G, blue: lights.B, yellow: lights.Y);
        s.LightsShown = lights;
        s.LightsWrittenAt = tick;
    }

    /// <summary>Green alone on cards; in play every button that does something for this player right now.</summary>
    private (bool R, bool G, bool B, bool Y) Lights(int seat)
    {
        if (Phase != HearthsteadPhase.Playing || Round is not { Phase: RoundPhase.Play } r) return (false, true, false, false);
        var p = r.Players[seat];
        if (p.Locked || p.Dead > 0) return (false, false, false, false);
        return (true, true, p.Item is { Count: > 0 }, false);
    }

    private bool GreenPressed => seats.Any(s => (s.Pressed & Buttons.Green) != 0);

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
        phaseTicks++;
        switch (Phase)
        {
            case HearthsteadPhase.Title: Title(); break;
            case HearthsteadPhase.Playing:
                var r = Round!;
                if (GreenPressed) r.Skip();
                r.Step(seats[0].Pad, seats[1].Pad);
                if (r.Phase == RoundPhase.Done) ShowResults(r);
                break;
            case HearthsteadPhase.Results:
                Round!.Step();
                if (GreenPressed && phaseTicks > 60 || phaseTicks > 60 * 8) AfterResults();
                break;
            case HearthsteadPhase.Crown:
                Round!.Step();
                if (GreenPressed && phaseTicks > 60 || phaseTicks > 60 * 8) Finish(Crowns[0], Crowns[1]);
                break;
        }
        foreach (var s in seats) (s.Pressed, s.Pushed) = (Buttons.None, JoystickDirection.None);
    }

    private void Title()
    {
        backdrop!.Players[0].Yaw += .12 / TicksPerSecond;
        var pushed = seats[0].Pushed | seats[1].Pushed;
        var move = (pushed.IsDown() || pushed.IsRight() ? 1 : 0) - (pushed.IsUp() || pushed.IsLeft() ? 1 : 0);
        if (move != 0)
        {
            Choice = (Choice + move + Choices.Length) % Choices.Length;
            Sfx.Play(Sfx.Tick);
        }
        if (!GreenPressed || phaseTicks < 20) return;
        Sfx.Play(Sfx.Select);
        Mixing = Choices[Choice].Kind == null;
        Begin(Choices[Choice].Kind ?? Deal());
        backdrop = null;
    }

    /// <summary>The Mix's next game: any of the three but the one just played.</summary>
    private GameKind Deal()
    {
        var games = Choices.Where(c => c.Kind != null && c.Kind != Round?.Kind).Select(c => c.Kind!.Value).ToArray();
        return games[random.Next(games.Length)];
    }

    private void Begin(GameKind kind)
    {
        Round = new Round(kind, Humans, random);
        Go(HearthsteadPhase.Playing);
    }

    private void Go(HearthsteadPhase phase) => (Phase, phaseTicks) = (phase, 0);

    private void ShowResults(Round r)
    {
        RoundsPlayed++;
        if (Mixing && r.Winner >= 0) Crowns[r.Winner]++;
        var lost = r.Kind == GameKind.NightRaid ? !r.Held : Humans == 1 && r.Winner == 1;
        Sfx.Play(lost ? Sfx.PowerDown : Sfx.LevelUp);
        Go(HearthsteadPhase.Results);
    }

    private void AfterResults()
    {
        var r = Round!;
        if (Mixing && RoundsPlayed < MixRounds && Crowns.Max() < CrownsToWin)
        {
            Begin(Deal());
            return;
        }
        if (Mixing)
        {
            Sfx.Play(Sfx.BigClear);
            Go(HearthsteadPhase.Crown);
        }
        else if (Raid) State = !r.Held ? GameOverState.EndOfGame : mode == HearthsteadMode.Raid ? GameOverState.Player1Wins : GameOverState.TeamWins;
        else Finish(r.Winner == 0 ? 1 : 0, r.Winner == 1 ? 1 : 0);
    }

    private void Finish(int a, int b)
    {
        if (State == GameOverState.None) State = a > b ? GameOverState.Player1Wins : b > a ? GameOverState.Player2Wins : GameOverState.Draw;
    }
}
